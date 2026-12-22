using System.Text;

namespace Lokad.Git;

public sealed partial class Repository
{
    private const string TagPrefix = "refs/tags/";

    /// <summary>
    /// Lists tag refs in name order. Patterns are case-sensitive shell globs on the UTF-8 bytes
    /// after refs/tags/. Any matching pattern suffices. Null or empty patterns select all tags.
    /// Specify a commit in mergedInto to include only tags whose peeled commits it reaches.
    /// </summary>
    public IEnumerable<GitReference> EnumerateTags(IEnumerable<string>? patterns = null, ObjectId? mergedInto = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var filters = new List<byte[]>();
        if (patterns is not null)
        {
            foreach (var pattern in patterns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                filters.Add(Encoding.UTF8.GetBytes(pattern));
            }
        }

        var candidates = new List<(GitReference Tag, ObjectId Commit)>();
        var missing = new HashSet<ObjectId>();
        using var cursor = mergedInto.HasValue ? new PackStore.Cursor(_packs) : null;
        foreach (var tag in _refs.Enumerate(cancellationToken, tagsOnly: true))
        {
            if (tag.Id is not { } id || !tag.Name.StartsWith(TagPrefix, StringComparison.Ordinal))
                continue;
            if (filters.Count > 0)
            {
                var name = Encoding.UTF8.GetBytes(tag.Name[TagPrefix.Length..]);
                if (!filters.Exists(pattern => ByteGlob.Matches(name, pattern, cancellationToken)))
                    continue;
            }
            if (!mergedInto.HasValue)
            {
                yield return tag;
                continue;
            }
            var target = PeelWithInfo(id, null, cancellationToken, cursor!);
            if (target.Kind == GitObjectKind.Commit)
            {
                candidates.Add((tag, target.Id));
                missing.Add(target.Id);
            }
        }

        if (!mergedInto.HasValue)
            yield break;
        // A single walk covers every candidate, including aliases.
        var tip = ReadCommit(mergedInto.Value, cancellationToken, cursor);
        missing.Remove(tip.Id);
        if (missing.Count > 0)
        {
            var shallow = _refs.ReadShallow(cancellationToken);
            if (shallow.Contains(tip.Id)) throw new ShallowHistoryException(tip.Id);
            FindAncestors(new Stack<ObjectId>(tip.Parents), missing, cancellationToken, shallow: shallow);
        }
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!missing.Contains(candidate.Commit))
                yield return candidate.Tag;
        }
    }

    // A selected tag may lead to a commit, tree or blob. Only commits
    // have parents. No dates, messages or snapshots are needed for this walk.
    private void FindAncestors(Stack<ObjectId> pending, HashSet<ObjectId> missing,
        CancellationToken token, PackStore? quarantine = null, IReadOnlySet<ObjectId>? shallow = null,
        IReadOnlySet<ObjectId>? selectedRoots = null)
    {
        using var cursor = new PackStore.Cursor(_packs);
        using var incoming = quarantine == null ? null : new PackStore.Cursor(quarantine);
        var seen = new HashSet<ObjectId>(ObjectId.DigestComparer.Instance);
        Span<byte> scratch = stackalloc byte[GitObject.BufferedLimit];
        using var batch = new CommitBatch();
        ObjectId? boundary = null;
        while (pending.TryPop(out var id))
        {
            token.ThrowIfCancellationRequested();
            if (!seen.Add(id)) continue;
            if (missing.Remove(id) && missing.Count == 0) break;
            if (shallow?.Contains(id) == true)
            {
                boundary ??= id;
                continue;
            }
            if (cursor.TryReadAncestry(id, scratch, null, -1, -1, out int length))
            {
                batch.Add(id, scratch[..length]);
                GitCommit.ReadAncestry(scratch[..length], Format, pending);
                continue;
            }
            batch.Flush();
            using var obj = incoming?.TryReadActiveOrCached(id, token) ?? incoming?.TryRead(id, token) ??
                ReadForConnectivity(id, cursor, token) ?? throw new GitObjectNotFoundException(id);
            if (obj.Kind == GitObjectKind.Commit)
                GitCommit.ReadAncestry(Metadata(obj, obj.Kind, token), Format, pending);
            else if (selectedRoots?.Contains(id) != true)
                throw new InvalidDataException("A commit parent must be a commit.");
            else
            {
                var peeled = PeelWithInfo(id, null, token, cursor, incoming);
                if (peeled.Kind == GitObjectKind.Commit) pending.Push(peeled.Id);
            }
        }
        batch.Flush();
        if (missing.Count != 0 && boundary.HasValue) throw new ShallowHistoryException(boundary.Value);
    }

    /// <summary>
    /// Returns the closest reachable short tag name, or null when no tag is reachable.
    /// Like git describe --tags --abbrev=0, considers the first ten tagged commits and
    /// prefers newer annotations over lightweight tags on the same commit.
    /// </summary>
    public string? DescribeTag(ObjectId commit, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tags = new Dictionary<ObjectId, TagName>();
        using (var cursor = new PackStore.Cursor(_packs))
        foreach (var reference in EnumerateTags(cancellationToken: cancellationToken))
        {
            var target = PeelWithInfo(reference.Id!.Value, null, cancellationToken, cursor);
            if (target.Kind != GitObjectKind.Commit)
                continue;
            long? date = target.Tag is null ? null : target.Tag.Tagger?.When.ToUnixTimeSeconds() ?? 0;
            if (!tags.TryGetValue(target.Id, out var current) || Nullable.Compare(date, current.Date) > 0)
                tags[target.Id] = new TagName(reference.Name[TagPrefix.Length..], target.Tag?.Name, date);
        }

        if (tags.Count == 0)
        {
            ReadCommit(commit, cancellationToken);
            return null;
        }

        // A tag's distance is the number of visited commits outside its ancestry.
        // Count the complementary set for all candidates at once. Propagate marks
        // in discovery order: Git does not revisit an ancestor that clock skew
        // caused it to visit before a descendant, and stops at the eleventh tag.
        const int maxCandidates = 10;
        var candidates = new List<TagName>(maxCandidates);
        var marks = new Dictionary<ObjectId, int>();
        var counts = new int[maxCandidates];
        bool linear = true;
        var boundaries = _refs.ReadShallow(cancellationToken);
        foreach (var item in WalkByTime(commit, null, null, cancellationToken, boundaries))
        {
            marks.Remove(item.Id, out int mask);
            if (tags.TryGetValue(item.Id, out var tag))
            {
                // After a merge distances matter only if another tag could
                // win. Preserve the incomplete-history check in shallow repos.
                if (linear || (tags.Count == 1 && boundaries.Count == 0))
                    return tag.ShortName();
                if (candidates.Count == maxCandidates)
                    break;
                mask |= 1 << candidates.Count;
                candidates.Add(tag);
            }
            linear &= item.Parents.Count <= 1;
            if (mask == 0)
                continue;
            for (int i = 0; i < candidates.Count; i++)
                counts[i] += (mask >> i) & 1;
            foreach (var parent in item.Parents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                marks[parent] = marks.GetValueOrDefault(parent) | mask;
            }
        }
        // Discovery order breaks equal-distance ties.
        return candidates.Count == 0 ? null : candidates[Array.IndexOf(counts, counts.Max())].ShortName();
    }

    private readonly record struct TagName(string Name, string? EmbeddedName, long? Date)
    {
        internal string ShortName()
        {
            // Git forces a long description for an externally renamed annotation.
            if (EmbeddedName is not null && EmbeddedName != Name)
                throw new NotSupportedException("The selected ref differs from the name in its tag object.");
            return Name;
        }
    }
}
