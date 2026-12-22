namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Fetches a configured remote via a local path, HTTPS or application-provided SSH.
    /// Network transfers negotiate Git protocol v2. The caller owns the transfer services.</summary>
    public async Task<GitFetchResult> FetchAsync(string remote, GitIdentity committer, GitFetchOptions? options = null,
        GitTransferOptions? transfer = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        var settings = PrepareFetch(remote, committer, options, cancellationToken);
        var connection = await IGitConnection.OpenAsync(settings.FetchUrls[0], transfer, cancellationToken).ConfigureAwait(false);
        if (connection == null) return FetchLocal(settings, committer, options, cancellationToken);
        return await FetchOverProtocolAsync(connection, settings, committer, options, transfer?.Progress, cancellationToken)
            .ConfigureAwait(false);
    }

    internal async Task<GitFetchResult> FetchOverProtocolAsync(IGitConnection connection, GitRemote remote,
        GitIdentity committer, GitFetchOptions options, IProgress<long>? progress, CancellationToken token)
    {
        await using var lifetime = connection.ConfigureAwait(false);
        try
        {
            var protocol = new UploadPack(connection);
            var refs = await protocol.DiscoverAsync(token).ConfigureAwait(false);
            var selection = new FetchSelection(remote, options, refs.Refs, refs.Head, token);
            return await ReceiveFetchAsync(connection, protocol, refs, selection, committer, options, progress, token)
                .ConfigureAwait(false);
        }
        catch (EndOfStreamException) when (connection is SshConnection)
        {
            await connection.CompleteAsync(token).ConfigureAwait(false);
            throw;
        }
    }

    private async Task<GitFetchResult> ReceiveFetchAsync(IGitConnection connection, UploadPack protocol,
        RemoteRefs refs, FetchSelection selection, GitIdentity? committer, GitFetchOptions options,
        IProgress<long>? progress, CancellationToken token)
    {
        if (refs.Format != Format) throw new NotSupportedException("The remote has a different object format.");
        var local = EnumerateReferences(token).ToDictionary(r => r.Name, StringComparer.Ordinal);
        using var transaction = new MetadataTransaction();
        transaction.Reserve(Path.Combine(CommonDirectory, "shallow"));
        var previous = _refs.ReadShallow(token);
        var next = new HashSet<ObjectId>(previous);
        byte[]? Fingerprint() => PollFingerprint(null, selection, local, previous, token);
        var proof = Fingerprint();
        if (proof != null && proof.AsSpan().SequenceEqual(_verifiedPoll))
        {
            await connection.CompleteAsync(token).ConfigureAwait(false);
            var updates = PlanFetch(this, selection, local, token);
            return PublishFetch(transaction, selection, updates, options, committer, refs.Head,
                previous, previous, 0, 0, token);
        }
        using var pack = new IncomingPack(this);
        long bytes = 0;
        var wants = selection.Wants.Values.Distinct().ToArray();
        // A depth change, an exact request or include-tag can require data
        // even for tips that we already have.
        bool requestAll = options.ExactCommit.HasValue || options.Depth.HasValue ||
            options.Deepen.HasValue || options.Unshallow ||
            options.Tags == GitFetchTags.Auto && refs.Peeled.Keys.Any(name => !local.ContainsKey(name));
        var requested = requestAll ? wants : wants.Where(id => !Present(id)).ToArray();
        if (requested.Length > 0)
        {
            using var stream = Scratch.CreateFile();
            // The previous tips of changed branches are the most useful
            // common bases. Give them priority in the single negotiation round.
            var prior = selection.Destinations
                .Where(pair => local.GetValueOrDefault(pair.Key)?.Id != pair.Value.Id)
                .Select(pair => local.GetValueOrDefault(pair.Key)?.Id);
            var haves = prior.Append(FindReference("HEAD", token)?.Id).Concat(local.Values.Select(r => r.Id))
                .OfType<ObjectId>().Distinct().Where(id => Present(id, GitObjectKind.Commit)).Take(256);
            next = await protocol.ReceiveAsync(stream, Format, options, requested, haves, previous, progress, token)
                .ConfigureAwait(false);
            bytes = stream.Length;
            await connection.CompleteAsync(token).ConfigureAwait(false);
            WirePack.Ingest(this, stream, pack, token);
            pack.Prepare(token);
        }
        else await connection.CompleteAsync(token).ConfigureAwait(false);

        // A valid wire checksum alone says nothing about reachability.
        // Traverse with the quarantined pack overlaid on current storage.
        var kinds = VisitObjects(wants, ObjectWalk.Reachable, null, token, next, quarantine: pack.VerifiedStore);
        if (options.ExactCommit is { } exact && kinds[exact] != GitObjectKind.Commit)
            throw new GitFetchRejectedException("The requested object is not a commit.");
        foreach (var boundary in next)
            if (!previous.Contains(boundary) && kinds.GetValueOrDefault(boundary) != GitObjectKind.Commit)
                throw new InvalidDataException("Remote returned an unrelated shallow boundary.");
        foreach (var boundary in previous)
            if (!next.Contains(boundary) && !kinds.ContainsKey(boundary))
                throw new InvalidDataException("Remote removed an unrelated shallow boundary.");
        if (options.Tags == GitFetchTags.Auto && options.ExactCommit == null)
        {
            var tags = new List<ObjectId>();
            foreach (var (name, id) in refs.Refs)
            {
                token.ThrowIfCancellationRequested();
                if (!name.StartsWith("refs/tags/", StringComparison.Ordinal) || local.ContainsKey(name) ||
                    selection.Wants.ContainsKey(name) || selection.Excluded(name)) continue;
                if (!kinds.ContainsKey(refs.Peeled.GetValueOrDefault(name, id))) continue;
                selection.AddTag(name, id);
                tags.Add(id);
            }
            VisitObjects(tags, ObjectWalk.Reachable, null, token, next, kinds, pack.VerifiedStore);
        }
        // Recheck the exact inputs after the walk before retaining its result.
        if (proof != null && pack.Count == 0 && proof.AsSpan().SequenceEqual(Fingerprint()))
            _verifiedPoll = proof;
        pack.Publish(token);
        var changes = PlanFetch(this, selection, local, token);
        return PublishFetch(transaction, selection, changes, options, committer, options.ExactCommit ?? refs.Head,
            previous, next, pack.Count, bytes, token);

        bool Present(ObjectId id, GitObjectKind? kind = null)
        {
            try
            {
                using var obj = ReadObject(id, token);
                return kind == null || obj.Kind == kind;
            }
            catch (GitObjectNotFoundException) { return false; }
        }
    }
}
