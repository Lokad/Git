using System.Text;

namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Fetches a configured local remote without changing the working tree.
    /// The new pack becomes visible before the conditional reference batch.</summary>
    public GitFetchResult Fetch(string remote, GitIdentity committer, GitFetchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        options ??= new();
        var settings = PrepareFetch(remote, committer, options, cancellationToken);
        return FetchLocal(settings, committer, options, cancellationToken);
    }

    private GitRemote PrepareFetch(string remote, GitIdentity committer, GitFetchOptions options,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(committer);
        cancellationToken.ThrowIfCancellationRequested();
        options.Validate(Format);
        return FindRemote(remote) ?? throw new KeyNotFoundException("Missing remote.");
    }

    internal GitFetchResult FetchLocal(GitRemote settings, GitIdentity committer, GitFetchOptions options,
        CancellationToken cancellationToken, Action? afterPack = null, Action<MetadataWriteStep, string>? before = null)
    {
        var (source, _) = OpenLocal(settings.FetchUrls[0], WorkingDirectory ?? GitDirectory);
        if (source.Format != Format) throw new NotSupportedException("The remote has a different object format.");
        if (options.ExactCommit is { } exact)
        {
            try
            {
                using var obj = source.ReadObject(exact, cancellationToken);
                if (obj.Kind != GitObjectKind.Commit)
                    throw new GitFetchRejectedException("The requested object is not a commit.");
            }
            catch (GitObjectNotFoundException)
            {
                throw new GitFetchRejectedException("The source did not provide the requested commit.");
            }
        }
        var advertised = options.ExactCommit != null ? new(StringComparer.Ordinal) : source.EnumerateReferences(cancellationToken)
            .Where(r => r.Id != null && !new RefName(r.Name).IsPrivate)
            .ToDictionary(r => r.Name, r => r.Id!.Value, StringComparer.Ordinal);
        var head = options.ExactCommit ?? source.FindReference("HEAD", cancellationToken)?.Id;
        var selection = new FetchSelection(settings, options, advertised, head, cancellationToken);
        var local = EnumerateReferences(cancellationToken).ToDictionary(r => r.Name, StringComparer.Ordinal);
        using var transaction = new MetadataTransaction(before);
        string shallowPath = Path.Combine(CommonDirectory, "shallow");
        transaction.Reserve(shallowPath);
        var previous = _refs.ReadShallow(cancellationToken);
        var boundaries = source.FetchBoundaries(options, selection.Wants.Values, previous, cancellationToken);

        byte[]? Fingerprint() => PollFingerprint(source, selection, local, boundaries, cancellationToken);
        var proof = Fingerprint();
        if (proof != null && proof.AsSpan().SequenceEqual(_verifiedPoll))
        {
            var updates = PlanFetch(source, selection, local, cancellationToken);
            afterPack?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return PublishFetch(transaction, selection, updates, options, committer, head,
                previous, previous, 0, 0, cancellationToken);
        }
        using var pack = new IncomingPack(this);
        var kinds = CopyMissing(source, selection.Wants.Values, boundaries, pack, cancellationToken);
        if (options.Tags == GitFetchTags.Auto && !options.ExactCommit.HasValue)
        {
            var tags = new List<ObjectId>();
            foreach (var (name, id) in advertised)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!name.StartsWith("refs/tags/", StringComparison.Ordinal) || local.ContainsKey(name) ||
                    selection.Wants.ContainsKey(name) || selection.Excluded(name)) continue;
                if (!kinds.ContainsKey(id) && !kinds.ContainsKey(source.Peel(id, null, cancellationToken))) continue;
                selection.AddTag(name, id);
                tags.Add(id);
            }
            CopyMissing(source, tags, boundaries, pack, cancellationToken, kinds);
        }

        var changes = PlanFetch(source, selection, local, cancellationToken);
        pack.Prepare(cancellationToken);
        // Recheck the exact inputs after the walk before retaining its result.
        if (proof != null && pack.Count == 0 && proof.AsSpan().SequenceEqual(Fingerprint()))
            _verifiedPoll = proof;
        pack.Publish(cancellationToken);
        afterPack?.Invoke();
        cancellationToken.ThrowIfCancellationRequested();

        var next = previous.Where(id => !kinds.ContainsKey(id)).ToHashSet();
        next.UnionWith(boundaries.Where(kinds.ContainsKey));
        return PublishFetch(transaction, selection, changes, options, committer, head, previous, next,
            pack.Count, pack.Bytes, cancellationToken);
    }

    private Dictionary<ObjectId, GitObjectKind> CopyMissing(Repository source, IEnumerable<ObjectId> roots,
        IReadOnlySet<ObjectId> boundaries, IncomingPack pack, CancellationToken cancellationToken,
        Dictionary<ObjectId, GitObjectKind>? visited = null)
    {
        using var cursor = new PackStore.Cursor(_packs);
        return source.VisitObjects(roots, ObjectWalk.Reachable, Transfer, cancellationToken, boundaries, visited);

        void Transfer(GitObject obj)
        {
            using var existing = _loose.TryRead(obj.Id, cancellationToken) ??
                cursor.TryReadActiveOrCached(obj.Id, cancellationToken, allowSnapshot: false) ??
                cursor.TryRead(obj.Id, cancellationToken, retainSnapshot: false);
            if (existing == null) pack.Add(obj, cancellationToken);
        }
    }

    private GitFetchResult PublishFetch(MetadataTransaction transaction, FetchSelection selection,
        List<GitReferenceUpdate> changes, GitFetchOptions options, GitIdentity? committer, ObjectId? head,
        IReadOnlySet<ObjectId> previous, IReadOnlySet<ObjectId> next, int objects, long bytes, CancellationToken token)
    {
        if (!previous.SetEquals(next))
            StageBoundaries(transaction, Path.Combine(CommonDirectory, "shallow"), next, token);
        var primary = StageFetchHead(transaction, selection, options.WriteFetchHead, head, token);
        _refs.StageUpdates(transaction, this, changes, committer, "fetch", token, ObjectWalk.Reachable, next);
        if (UpdatesCheckedOutBranch(changes, token))
            throw new GitFetchRejectedException("Cannot fetch into a checked-out branch.");
        transaction.Publish(token);
        return new(changes.AsReadOnly(), primary, objects, bytes);
    }

    private List<GitReferenceUpdate> PlanFetch(Repository source, FetchSelection selection,
        Dictionary<string, GitReference> local, CancellationToken token)
    {
        var changes = new List<GitReferenceUpdate>();
        foreach (var (name, target) in selection.Destinations)
        {
            token.ThrowIfCancellationRequested();
            var old = local.GetValueOrDefault(name);
            if (old?.SymbolicTarget != null) throw new GitFetchRejectedException("Cannot fetch into a symbolic ref.");
            if (old?.Id == target.Id) continue;
            if (!target.Forced && old?.Id is { } previous)
            {
                if (name.StartsWith("refs/tags/", StringComparison.Ordinal))
                    throw new GitFetchRejectedException("Replacing a tag requires a forced update.");
                if (name.StartsWith("refs/heads/", StringComparison.Ordinal))
                {
                    bool forward;
                    try { forward = source.IsAncestor(previous, target.Id, token); }
                    catch (GitObjectNotFoundException) { forward = false; }
                    if (!forward) throw new GitFetchRejectedException("A branch update is not a fast-forward.");
                }
            }
            changes.Add(new(name, old?.Value, new(target.Id)));
        }
        foreach (var (name, old) in local)
        {
            token.ThrowIfCancellationRequested();
            if (old.SymbolicTarget != null || new RefName(name).IsPrivate || !selection.Stale(name)) continue;
            changes.Add(new(name, old.Value, null));
        }
        if (UpdatesCheckedOutBranch(changes, token))
            throw new GitFetchRejectedException("Cannot fetch into a checked-out branch.");
        return changes;
    }

    private ObjectId? StageFetchHead(MetadataTransaction transaction, FetchSelection selection, bool write,
        ObjectId? preferred, CancellationToken token)
    {
        var wants = selection.Wants.OrderByDescending(r => r.Value == preferred).ToArray();
        if (write)
        {
            string path = Path.Combine(GitDirectory, "FETCH_HEAD");
            transaction.Reserve(path);
            transaction.Stage(path, stream =>
            {
                for (int i = 0; i < wants.Length; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var (name, id) = wants[i];
                    string status = i == 0 ? "" : "not-for-merge";
                    stream.Write(Encoding.UTF8.GetBytes($"{id}\t{status}\t{name}\n"));
                }
            }, token);
        }
        return wants.Length == 0 ? null : wants[0].Value;
    }
}
