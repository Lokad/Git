using System.Collections;

namespace Lokad.Git;

/// <summary>Traversal order for commits reachable through all parents.</summary>
public enum GitHistoryOrder
{
    /// <summary>Newest committer time among discovered commits, with stable discovery order for ties.</summary>
    Time,
    /// <summary>Commits precede all their parents. Newer committer times take priority among ready commits.</summary>
    Topological
}

public sealed partial class Repository
{
    /// <summary>
    /// Walks all parents from a commit, yielding each reachable commit once.
    /// A walk reaching a shallow boundary throws after yielding the visible history.
    /// </summary>
    public IEnumerable<GitCommit> WalkHistory(ObjectId tip, GitHistoryOrder order = GitHistoryOrder.Time,
        CancellationToken cancellationToken = default)
    {
        return order switch
        {
            GitHistoryOrder.Time => WalkByTime(tip, null, null, cancellationToken),
            GitHistoryOrder.Topological => WalkTopological(tip, cancellationToken),
            _ => throw new ArgumentOutOfRangeException(nameof(order))
        };
    }

    private IEnumerable<GitCommit> WalkTopological(ObjectId tip, CancellationToken token)
    {
        using var cursor = new PackStore.Cursor(_packs);
        foreach (var node in Topological(tip, null, cursor, token, keepCommits: true))
            yield return node.Commit ?? ReadCommit(node.Id, token, cursor);
    }

    private readonly record struct RangeKey(ObjectId Left, ObjectId Right, bool Symmetric, GitHistoryOrder Order);
    private sealed record RangeSnapshot(RangeKey Key, ObjectId[] Ids);
    private volatile RangeSnapshot? _lastRange;

    /// <summary>
    /// Yields commits reachable from right but not left (left..right). With symmetric set,
    /// yields commits reachable from exactly one tip (left...right). A short two-dot
    /// range in time order can stop at left unless full verification was requested.
    /// </summary>
    public IEnumerable<GitCommit> WalkRange(ObjectId left, ObjectId right, bool symmetric = false,
        GitHistoryOrder order = GitHistoryOrder.Time, CancellationToken cancellationToken = default)
    {
        if (order is not (GitHistoryOrder.Time or GitHistoryOrder.Topological))
            throw new ArgumentOutOfRangeException(nameof(order));
        if (left == right)
        {
            ReadCommit(right, cancellationToken);
            yield break;
        }

        // Repeated reports often resolve the same two immutable tips. Shallow
        // boundaries can change independently and must be checked every time.
        cancellationToken.ThrowIfCancellationRequested();
        var boundaries = _refs.ReadShallow(cancellationToken);
        var key = new RangeKey(left, right, symmetric, order);
        var cached = boundaries.Count == 0 ? _lastRange : null;
        if (cached?.Key == key)
        {
            using var replay = new PackStore.Cursor(_packs);
            foreach (var id in cached.Ids)
                yield return ReadCommit(id, cancellationToken, replay);
            yield break;
        }

        // Publish only after a complete, successful walk. Retain at most
        // one short sequence, with no decoded commit messages or graph.
        List<ObjectId>? ids = boundaries.Count == 0 ? [] : null;
        // A release may stay put while its branch advances. If both move,
        // try the previously verified branch tip as the common ancestor.
        ObjectId? verified = cached is null ? null :
            cached.Key.Left == left ? left : cached.Key.Right;
        foreach (var commit in ComputeRange(key, boundaries, verified, cancellationToken))
        {
            if (ids?.Count == 1024) ids = null;
            ids?.Add(commit.Id);
            yield return commit;
        }
        if (ids is not null) _lastRange = new RangeSnapshot(key, ids.ToArray());
    }

    private IEnumerable<GitCommit> ComputeRange(RangeKey key, IReadOnlySet<ObjectId> boundaries,
        ObjectId? verified, CancellationToken cancellationToken)
    {
        var (left, right, symmetric, order) = key;
        if (order == GitHistoryOrder.Time && !symmetric && verified is null)
        {
            if (boundaries.Count == 0 && !_layout.FullVerification &&
                TryShortRange(left, right, cancellationToken) is { } range)
            {
                foreach (var commit in range)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    yield return commit;
                }
                yield break;
            }

            var hidden = CheckTwoDotRange(left, right, boundaries, cancellationToken);
            foreach (var commit in WalkByTime(right, null, hidden, cancellationToken))
                yield return commit;
            yield break;
        }

        HashSet<ObjectId> excluded = [];
        using (var cursor = new PackStore.Cursor(_packs))
        foreach (var node in Topological(right, left, cursor, cancellationToken, boundaries, verified,
            keepCommits: order == GitHistoryOrder.Topological))
        {
            if (node.Reachable == Side.Both)
            {
                if (order == GitHistoryOrder.Time)
                    excluded.Add(node.Id);
                continue;
            }
            if (order == GitHistoryOrder.Topological && (symmetric || node.Reachable == Side.Right))
                yield return node.Commit ?? ReadCommit(node.Id, cancellationToken, cursor);
        }

        if (order == GitHistoryOrder.Time)
            foreach (var commit in WalkByTime(right, symmetric ? left : null, excluded, cancellationToken))
                yield return commit;
    }

    // If every path ends at left, every visited commit is a descendant
    // of left. None can also be its ancestor. Seeing any other root
    // invalidates that proof, even with perfectly ordered timestamps.
    // Buffer the result until we know, bounding both size and work on
    // divergent or long histories before falling back to the full walk.
    private List<GitCommit>? TryShortRange(ObjectId left, ObjectId right, CancellationToken token)
    {
        using var cursor = new PackStore.Cursor(_packs, probeIndex: true);
        var cutoff = ReadCommit(left, token, cursor).Committer.When;
        int older = 0;
        var range = new List<GitCommit>();
        int remaining = 12 << 20;
        foreach (var commit in WalkByTime(right, null, [left], token, shared: cursor))
        {
            if (commit.Parents.Count == 0 || range.Count == 1024 || commit.CacheCost > remaining)
                return null;
            // Older dates often mean a side branch forked before left.
            // Allow some clock skew. Dates only trigger the full walk,
            // never a decision to include or exclude a commit.
            if (commit.Committer.When < cutoff && ++older == 5)
                return null;
            remaining -= commit.CacheCost;
            range.Add(commit);
        }
        return range;
    }

    // For left..right, every commit on the left is excluded regardless of
    // its date or reachability from the right. No child counts or sort needed.
    // Check both sides before yielding any results, including the case where
    // a missing parent or shallow boundary is hidden by the exclusion.
    private HashSet<ObjectId> CheckTwoDotRange(ObjectId left, ObjectId right,
        IReadOnlySet<ObjectId> boundaries, CancellationToken token)
    {
        using var cursor = new PackStore.Cursor(_packs);
        var hidden = new HashSet<ObjectId>(ObjectId.DigestComparer.Instance);
        // A short range can exclude millions of commits from one pack.
        // Keep one bit per object in that index and reuse the exact lookup
        // for decoding. Other packs and loose objects still use full IDs.
        PackIndex? primary = null;
        BitArray? excluded = null;
        var pending = new Stack<ObjectId>();
        Span<byte> scratch = stackalloc byte[GitObject.BufferedLimit];
        // Parent IDs decoded ahead of verification stay local to this
        // search in the open pack. Check the batch before reading other
        // storage, reporting a boundary or traversing the visible side.
        using var batch = new CommitBatch();
        using var lookup = new PackIndex.AncestryLookup();
        // Excluded commits never populate the cache. If empty, avoid
        // a dictionary probe per ancestor for the rest of this search.
        bool useCache = !_commits.IsEmpty;
        bool shallow = boundaries.Count != 0;
        pending.Push(left);
        bool afterMerge = false;
        while (pending.TryPop(out var id))
        {
            token.ThrowIfCancellationRequested();
            bool hasSibling = afterMerge;
            afterMerge = false;
            // Two branches that immediately rejoin can leave the same
            // parent on top twice. Only one lookup is needed.
            if (pending.Count != 0 && pending.Peek() == id)
            {
                pending.Pop();
                hasSibling = false;
            }
            int count = pending.Count;
            int rank = -1;
            int ordinal = primary is null ? -1 : lookup.Find(primary, id, out rank);
            if (ordinal >= 0)
            {
                if (excluded![ordinal]) continue;
                excluded[ordinal] = true;
            }
            else if (!hidden.Add(id)) continue;
            if (useCache && _commits.Find(id) is { } cached)
            {
                foreach (var parent in cached.ParentIds) pending.Push(parent);
            }
            else if (cursor.TryReadAncestry(id, scratch, primary, ordinal, rank, out int decoded))
            {
                var bytes = scratch[..decoded];
                batch.Add(id, bytes);
                GitCommit.ReadAncestry(bytes, Format, pending);
            }
            else
            {
                batch.Flush();
                using var obj = ReadObject(id, token, cursor);
                var bytes = Metadata(obj, GitObjectKind.Commit, token);
                GitCommit.ReadAncestry(bytes, Format, pending);
                if (primary is null && cursor.ActiveIndex is { } index)
                {
                    primary = index;
                    excluded = new BitArray(index.Count);
                    // A previously resolved tip can already be in the
                    // commit cache before the walk opens its first pack.
                    foreach (var seen in hidden)
                    {
                        int position = index.FindOrdinal(seen);
                        if (position >= 0) excluded[position] = true;
                    }
                }
            }
            // Visit the two parents of a merge in their listed order.
            // A short branch often follows pack order if we visit the
            // sibling before continuing down a single-parent chain.
            // Resume depth-first traversal to avoid switching packs.
            int parents = pending.Count - count;
            afterMerge = parents > 1;
            if (parents == 2 || (hasSibling && parents == 1))
            {
                var parent = pending.Pop();
                var other = pending.Pop();
                pending.Push(parent);
                pending.Push(other);
            }
            if (shallow && boundaries.Contains(id))
            {
                batch.Flush();
                throw new ShallowHistoryException(id);
            }
        }

        batch.Flush();
        var visible = new HashSet<ObjectId>(ObjectId.DigestComparer.Instance);
        pending.Push(right);
        while (pending.TryPop(out var id))
        {
            token.ThrowIfCancellationRequested();
            if (hidden.Contains(id) || !visible.Add(id)) continue;
            int ordinal = primary?.FindOrdinal(id) ?? -1;
            if (ordinal >= 0 && excluded![ordinal])
            {
                // The time-ordered walk stops at its first encounter with
                // the excluded history on each path.
                hidden.Add(id);
                continue;
            }
            var commit = ReadCommit(id, token, cursor);
            if (boundaries.Contains(id)) throw new ShallowHistoryException(id);
            foreach (var parent in commit.ParentIds) pending.Push(parent);
        }
        return hidden;
    }

    /// <summary>
    /// Returns true for identical commits and for any path from descendant to ancestor.
    /// Throws if a shallow boundary prevents proving a negative result.
    /// </summary>
    public bool IsAncestor(ObjectId ancestor, ObjectId descendant, CancellationToken cancellationToken = default)
    {
        ReadCommit(ancestor, cancellationToken);
        return ancestor == descendant ||
            WalkHistory(descendant, cancellationToken: cancellationToken).Any(commit => commit.Id == ancestor);
    }

    /// <summary>
    /// Returns all best common ancestors of two commits, including multiple bases for criss-cross merges.
    /// Returns an empty list for unrelated histories. Requires complete ancestry.
    /// </summary>
    public IReadOnlyList<ObjectId> MergeBases(ObjectId left, ObjectId right, CancellationToken cancellationToken = default)
    {
        if (left == right)
        {
            ReadCommit(right, cancellationToken);
            return [right];
        }
        var bases = new List<ObjectId>();
        using var cursor = new PackStore.Cursor(_packs);
        foreach (var node in Topological(right, left, cursor, cancellationToken))
            if (node.Reachable == Side.Both && !node.HasCommonChild)
                bases.Add(node.Id);
        return bases.AsReadOnly();
    }

    private IEnumerable<GitCommit> WalkByTime(ObjectId right, ObjectId? left, HashSet<ObjectId>? excluded,
        CancellationToken token, IReadOnlySet<ObjectId>? boundaries = null, PackStore.Cursor? shared = null)
    {
        token.ThrowIfCancellationRequested();
        // Range callers check shallow boundaries when computing exclusions.
        if (excluded is null) boundaries ??= _refs.ReadShallow(token);
        using var local = shared is null ? new PackStore.Cursor(_packs) : null;
        var cursor = shared ?? local!;
        var seen = excluded ?? [];
        ObjectId? incomplete = null;
        var ready = new PriorityQueue<ObjectId, (long Time, int Sequence)>();
        // Keep only one decoded message alive, even for a merge with many parents.
        // On a linear history each object is still read just once.
        GitCommit? recent = null;
        void Discover(ObjectId id)
        {
            token.ThrowIfCancellationRequested();
            if (seen.Add(id))
            {
                recent = ReadCommit(id, token, cursor);
                ready.Enqueue(id, (-recent.Committer.When.ToUnixTimeSeconds(), seen.Count));
            }
        }

        if (left.HasValue)
            Discover(left.Value);
        Discover(right);
        while (ready.TryDequeue(out var id, out _))
        {
            token.ThrowIfCancellationRequested();
            var commit = recent?.Id == id ? recent : ReadCommit(id, token, cursor);
            yield return commit;
            if (boundaries?.Contains(id) == true)
                incomplete ??= id;
            else
                foreach (var parent in commit.Parents)
                    Discover(parent);
        }
        if (incomplete.HasValue)
            throw new ShallowHistoryException(incomplete.Value);
    }

    [Flags]
    private enum Side { Left = 1, Right = 2, Both = Left | Right }

    private sealed class HistoryNode(ObjectId id)
    {
        internal readonly ObjectId Id = id;
        internal IReadOnlyList<ObjectId> Parents = [];
        internal GitCommit? Commit;
        internal long Time;
        internal int Children;
        internal Side Reachable;
        internal bool HasCommonChild;
    }

    // Count children before walking so clock skew cannot put a parent ahead of
    // its descendants. A bounded set of decoded results can survive the gap
    // between discovery and emission even if a walk outgrows the shared cache.
    // Merge-base and exclusion-only traversals need only edges and timestamps.
    private IEnumerable<HistoryNode> Topological(ObjectId right, ObjectId? left,
        PackStore.Cursor cursor, CancellationToken token, IReadOnlySet<ObjectId>? boundaries = null,
        ObjectId? verified = null, bool keepCommits = false)
    {
        token.ThrowIfCancellationRequested();
        int remaining = keepCommits ? 12 << 20 : 0;
        boundaries ??= _refs.ReadShallow(token);
        ObjectId? incomplete = null;
        var nodes = new Dictionary<ObjectId, HistoryNode>(ObjectId.DigestComparer.Instance);
        var pending = new Queue<HistoryNode>();
        HistoryNode Discover(ObjectId id)
        {
            token.ThrowIfCancellationRequested();
            if (!nodes.TryGetValue(id, out var node))
            {
                node = new HistoryNode(id);
                nodes.Add(id, node);
                pending.Enqueue(node);
            }
            return node;
        }

        Discover(right).Reachable = Side.Right;
        if (left.HasValue)
            Discover(left.Value).Reachable |= Side.Left;
        // For a range, defer the ancestry of one previously verified commit.
        // If it is the only leaf in the remaining DAG, every path from both
        // endpoints reaches it. Its parents are necessarily excluded. Any
        // other root (including a side branch forked earlier) invalidates
        // this shortcut, so expand the deferred node before sorting.
        HistoryNode? deferred = null;
        while (pending.TryDequeue(out var node))
        {
            if (node.Id == verified)
            {
                deferred = node;
                continue;
            }
            var commit = ReadCommit(node.Id, token, cursor);
            if (commit.CacheCost <= remaining)
            {
                remaining -= commit.CacheCost;
                node.Commit = commit;
            }
            node.Time = commit.Committer.When.ToUnixTimeSeconds();
            if (boundaries.Contains(node.Id))
            {
                // Missing edges can change both range membership and merge bases.
                if (left.HasValue)
                    throw new ShallowHistoryException(node.Id);
                incomplete ??= node.Id;
                continue;
            }
            node.Parents = commit.Parents;
            if (node.Parents.Count == 0 && verified.HasValue)
            {
                verified = null;
                if (deferred is not null) pending.Enqueue(deferred);
            }
            foreach (var parent in node.Parents)
                Discover(parent).Children++;
        }

        var ready = new PriorityQueue<HistoryNode, (long Time, int Sequence)>();
        int sequence = 0;
        foreach (var node in nodes.Values)
        {
            token.ThrowIfCancellationRequested();
            if (node.Children == 0)
                ready.Enqueue(node, (-node.Time, sequence++));
        }
        while (ready.TryDequeue(out var node, out _))
        {
            token.ThrowIfCancellationRequested();
            yield return node;
            node.Commit = null;
            foreach (var id in node.Parents)
            {
                token.ThrowIfCancellationRequested();
                var parent = nodes[id];
                parent.Reachable |= node.Reachable;
                // A common ancestor is non-maximal exactly when it has a common child.
                parent.HasCommonChild |= node.Reachable == Side.Both;
                if (--parent.Children == 0)
                    ready.Enqueue(parent, (-parent.Time, sequence++));
            }
        }
        if (sequence != nodes.Count)
            throw new InvalidDataException("Cyclic commit ancestry.");
        if (incomplete.HasValue)
            throw new ShallowHistoryException(incomplete.Value);
    }
}
