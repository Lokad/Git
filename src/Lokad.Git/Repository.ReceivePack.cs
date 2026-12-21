namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Pushes to one local, HTTPS or SSH destination. Once transmission begins, a missing
    /// status is reported as Unknown. Read the remote refs before retrying with a new lease.</summary>
    public async Task<GitPushResult> PushAsync(string remote, IReadOnlyList<GitPushUpdate> updates, GitIdentity actor,
        GitPushOptions? options = null, GitTransferOptions? transfer = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(updates);
        cancellationToken.ThrowIfCancellationRequested();
        CheckSigning("push");
        string url = PushUrl(remote, options?.DestinationIndex);
        bool atomic = options?.Atomic == true;
        var connection = await OpenPushAsync(url, transfer ?? new(), cancellationToken).ConfigureAwait(false);
        if (connection == null) return PushLocal(url, updates, actor, atomic, cancellationToken);
        return await PushOverProtocolAsync(connection, updates, atomic, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Reads currently advertised direct IDs at the effective push URL without sending any updates.</summary>
    public async Task<IReadOnlyDictionary<string, ObjectId>> ReadPushReferencesAsync(string remote,
        int? destinationIndex = null, GitTransferOptions? transfer = null, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string url = PushUrl(remote, destinationIndex);
        var connection = await OpenPushAsync(url, transfer ?? new(), cancellationToken).ConfigureAwait(false);
        if (connection == null)
            return LocalReceiver(url).EnumerateReferences(cancellationToken).Where(r => r.Id != null && !new RefName(r.Name).IsPrivate)
                .ToDictionary(r => r.Name, r => r.Id!.Value, StringComparer.Ordinal);
        await using var lifetime = connection.ConfigureAwait(false);
        var protocol = new ReceivePack(connection, Format);
        var refs = await protocol.DiscoverAsync(cancellationToken).ConfigureAwait(false);
        await protocol.EndWithoutCommandsAsync(cancellationToken).ConfigureAwait(false);
        return refs;
    }

    private static async Task<IPushConnection?> OpenPushAsync(string url, GitTransferOptions options, CancellationToken token)
    {
        if (GitSshRequest.IsSsh(url))
            return await SshConnection.OpenAsync(options.SshTransport, GitSshRequest.Parse(url, GitSshService.ReceivePack), token)
                .ConfigureAwait(false);
        if (url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return new HttpsConnection(url, options, push: true);
        return null;
    }

    internal async Task<GitPushResult> PushOverProtocolAsync(IPushConnection connection,
        IReadOnlyList<GitPushUpdate> updates, bool atomic, CancellationToken token)
    {
        await using var lifetime = connection.ConfigureAwait(false);
        var protocol = new ReceivePack(connection, Format);
        var refs = await protocol.DiscoverAsync(token).ConfigureAwait(false);
        var batch = new PushBatch(this, updates, refs, token);
        var commands = protocol.Select(batch, atomic);
        if (commands.Length == 0)
        {
            await protocol.EndWithoutCommandsAsync(token).ConfigureAwait(false);
            return batch.Result();
        }

        using var request = Scratch.CreateFile();
        protocol.WriteCommands(request, commands, atomic);
        long header = request.Position;
        var roots = commands.Select(c => c.Target).OfType<ObjectId>().ToArray();
        int objects = 0;
        if (roots.Length != 0)
        {
            // A remote tag or a divergent branch can prove ownership of
            // shared ancestors even when its tip is outside the outgoing
            // graph. Limit these additional walks to refs known locally.
            var empty = new HashSet<ObjectId>();
            var reachable = VisitObjects(roots, empty, null, token);
            var local = EnumerateReferences(token).Select(r => r.Id).OfType<ObjectId>().ToHashSet();
            var known = refs.Values.Where(id => reachable.ContainsKey(id) || local.Contains(id));
            var shared = VisitObjects(known, _refs.ReadShallow(token), null, token);
            using var pack = new PackWriter(request, Format, leaveOpen: true);
            VisitObjects(roots, empty, obj => pack.Add(obj, token), token, shared);
            pack.Finish(token);
            objects = pack.Count;
        }
        request.Position = 0;
        token.ThrowIfCancellationRequested();
        try
        {
            await protocol.ReportAsync(request, commands, batch, atomic, token).ConfigureAwait(false);
            await connection.CompleteAsync(token).ConfigureAwait(false);
        }
        catch (GitAuthenticationException) { throw; }
        catch (Exception error) when (error is IOException or InvalidDataException or HttpRequestException or
            OperationCanceledException or ObjectDisposedException)
        {
            // Publication may have happened. Preserve confirmed per-ref outcomes
            // and leave all other commands unknown. Never retry transmission.
        }
        return batch.Result(objects, request.Length - header);
    }
}
