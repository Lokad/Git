using System.Text;

namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Fetches a configured local remote without changing the working tree.
    /// The new pack becomes visible before the conditional reference batch.</summary>
    public GitFetchResult Fetch(string remote, GitIdentity committer, GitFetchOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(committer);
        cancellationToken.ThrowIfCancellationRequested();
        options ??= new();
        if (!Enum.IsDefined(options.Tags)) throw new ArgumentOutOfRangeException(nameof(options));
        var settings = FindRemote(remote) ?? throw new KeyNotFoundException("Missing remote.");
        var (source, _) = OpenLocal(settings.FetchUrls[0], WorkingDirectory ?? GitDirectory);
        if (source.Format != Format) throw new NotSupportedException("The remote has a different object format.");
        var advertised = source._refs.Enumerate(cancellationToken)
            .Where(r => r.Id != null && !new RefName(r.Name).IsPrivate)
            .ToDictionary(r => r.Name, r => r.Id!.Value, StringComparer.Ordinal);
        var head = source.FindReference("HEAD")?.Id;
        var selection = new FetchSelection(settings, options, advertised, head, cancellationToken);
        var local = _refs.Enumerate(cancellationToken).ToDictionary(r => r.Name, StringComparer.Ordinal);
        var boundaries = source._refs.ReadShallow(cancellationToken);
        if (boundaries.Count != 0 || _refs.ReadShallow(cancellationToken).Count != 0)
            throw new NotSupportedException("Full fetch requires complete source and destination histories.");

        using var pack = new IncomingPack(this);
        using var cursor = new PackStore.Cursor(_packs);
        var kinds = source.VisitObjects(selection.Wants.Values, boundaries, Transfer, cancellationToken);
        if (options.Tags == GitFetchTags.Auto)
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
            source.VisitObjects(tags, boundaries, Transfer, cancellationToken, kinds);
        }

        var changes = PlanFetch(source, selection, local, cancellationToken);
        pack.Prepare(cancellationToken);
        pack.Publish(cancellationToken);

        using var transaction = new ReferenceFiles();
        var primary = StageFetchHead(transaction, selection, options.WriteFetchHead, head, cancellationToken);
        _refs.StageUpdates(transaction, this, changes, committer, "fetch", cancellationToken);
        transaction.Publish(cancellationToken);
        return new(changes.AsReadOnly(), primary, pack.Count, pack.Bytes);

        void Transfer(GitObject obj)
        {
            using var existing = _loose.TryRead(obj.Id, cancellationToken) ??
                cursor.TryReadCurrent(obj.Id, cancellationToken, allowSnapshot: false) ??
                cursor.TryRead(obj.Id, cancellationToken, retainSnapshot: false);
            if (existing == null) pack.Add(obj, cancellationToken);
        }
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
            CheckDestination(name);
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
            CheckDestination(name);
            changes.Add(new(name, old.Value, null));
        }
        return changes;

        void CheckDestination(string name)
        {
            if (!name.StartsWith("refs/heads/", StringComparison.Ordinal)) return;
            if (!IsBare && FindReference("HEAD")?.SymbolicTarget == name)
                throw new GitFetchRejectedException("Cannot fetch into a checked-out branch.");
            CheckOtherWorktrees(name, token);
        }
    }

    private ObjectId? StageFetchHead(ReferenceFiles transaction, FetchSelection selection, bool write,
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
