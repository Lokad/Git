namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Fetches a configured remote via a local path, HTTPS or application-provided SSH.
    /// Network transfers negotiate Git protocol v2. The caller owns the transfer services.</summary>
    public async Task<GitFetchResult> FetchAsync(string remote, GitIdentity committer, GitFetchOptions? options = null,
        GitTransferOptions? transfer = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(committer);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new();
        options.Validate(Format);
        var settings = FindRemote(remote) ?? throw new KeyNotFoundException("Missing remote.");
        var url = settings.FetchUrls[0];
        var connection = await OpenConnectionAsync(url, transfer ?? new(), cancellationToken).ConfigureAwait(false);
        if (connection == null) return Fetch(remote, committer, options, cancellationToken);
        return await FetchOverProtocolAsync(connection, settings, committer, options, transfer?.Progress, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async Task<IUploadConnection?> OpenConnectionAsync(string url, GitTransferOptions options,
        CancellationToken token)
    {
        if (GitSshRequest.IsSsh(url))
            return await SshConnection.OpenAsync(options.SshTransport, GitSshRequest.Parse(url, GitSshService.UploadPack), token)
                .ConfigureAwait(false);
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return new HttpsConnection(url, options);
        return null;
    }

    internal async Task<GitFetchResult> FetchOverProtocolAsync(IUploadConnection connection, GitRemote remote,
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

    private async Task<GitFetchResult> ReceiveFetchAsync(IUploadConnection connection, UploadPack protocol,
        RemoteRefs refs, FetchSelection selection, GitIdentity? committer, GitFetchOptions options,
        IProgress<long>? progress, CancellationToken token)
    {
        options.Validate(Format);
        if (refs.Format != Format) throw new NotSupportedException("The remote has a different object format.");
        var local = _refs.Enumerate(token).ToDictionary(r => r.Name, StringComparer.Ordinal);
        using var transaction = new ReferenceFiles();
        transaction.Reserve(Path.Combine(CommonDirectory, "shallow"));
        var previous = _refs.ReadShallow(token);
        var next = new HashSet<ObjectId>(previous);
        using var pack = new IncomingPack(this);
        long bytes = 0;
        var wants = selection.Wants.Values.Distinct().ToArray();
        if (wants.Length > 0 && (options.ExactCommit.HasValue || options.Depth.HasValue ||
            options.Deepen.HasValue || options.Unshallow || wants.Any(id => !Present(id)) ||
            options.Tags == GitFetchTags.Auto && refs.Peeled.Any(p => !local.ContainsKey(p.Key))))
        {
            using var stream = Scratch.CreateFile();
            var haves = local.Values.Select(r => r.Id).Append(FindReference("HEAD")?.Id)
                .OfType<ObjectId>().Distinct().Where(id => Present(id, GitObjectKind.Commit)).Take(256);
            next = await protocol.ReceiveAsync(stream, Format, options, wants, haves, previous, progress, token)
                .ConfigureAwait(false);
            bytes = stream.Length;
            await connection.CompleteAsync(token).ConfigureAwait(false);
            WirePack.Ingest(this, stream, pack, token);
            pack.Prepare(token);
        }
        else await connection.CompleteAsync(token).ConfigureAwait(false);

        // A valid wire checksum alone says nothing about reachability.
        // Traverse with the quarantined pack overlaid on current storage.
        var kinds = VisitObjects(wants, next, null, token, quarantine: pack.VerifiedStore);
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
            VisitObjects(tags, next, null, token, kinds, pack.VerifiedStore);
        }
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
