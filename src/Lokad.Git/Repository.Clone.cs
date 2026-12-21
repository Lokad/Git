namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Clones a local path or file URL into a new independent bare repository.
    /// The destination must be absent or empty. A branch selects symbolic HEAD.
    /// A tag or full commit ID selects detached HEAD.</summary>
    public static Repository CloneBare(string source, string destination, string? revision = null,
        CancellationToken cancellationToken = default) =>
        CloneLocal(source, destination, revision, true, cancellationToken);

    /// <summary>Clones a local path or file URL into a new independent working tree.
    /// Tracks the selected source branch or checks out a tag or full commit ID detached.
    /// The destination must be absent or empty.</summary>
    public static Repository Clone(string source, string destination, string? revision = null,
        CancellationToken cancellationToken = default) =>
        CloneLocal(source, destination, revision, false, cancellationToken);

    /// <summary>Clones a local or protocol v2 repository with a working tree.</summary>
    public static Task<Repository> CloneAsync(string source, string destination, string? revision = null,
        GitTransferOptions? transfer = null, CancellationToken cancellationToken = default) =>
        CloneRemoteAsync(source, destination, revision, false, transfer ?? new(), cancellationToken);

    /// <summary>Clones a local or protocol v2 repository into independent bare storage.</summary>
    public static Task<Repository> CloneBareAsync(string source, string destination, string? revision = null,
        GitTransferOptions? transfer = null, CancellationToken cancellationToken = default) =>
        CloneRemoteAsync(source, destination, revision, true, transfer ?? new(), cancellationToken);

    private static async Task<Repository> CloneRemoteAsync(string source, string destination, string? revision,
        bool bare, GitTransferOptions transfer, CancellationToken token)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        token.ThrowIfCancellationRequested();
        var connection = await OpenConnectionAsync(source, transfer, token).ConfigureAwait(false);
        if (connection == null) return CloneLocal(source, destination, revision, bare, token);
        await using var lifetime = connection.ConfigureAwait(false);
        try
        {
            var protocol = new UploadPack(connection);
            var remote = await protocol.DiscoverAsync(token).ConfigureAwait(false);
            var input = CloneSelection.Select(source, remote, revision);
            using var stage = new CloneDirectory(null, destination);
            var clone = input.Initialize(stage, bare);
            var options = new GitFetchOptions { Tags = GitFetchTags.None, WriteFetchHead = false };
            var selection = new FetchSelection(input.Refs, input.Tip, options);
            await clone.ReceiveFetchAsync(connection, protocol, remote, selection, null, options, transfer.Progress, token)
                .ConfigureAwait(false);
            return FinishClone(clone, stage, input, token);
        }
        catch (EndOfStreamException) when (connection is SshConnection)
        {
            await connection.CompleteAsync(token).ConfigureAwait(false);
            throw;
        }
    }

    private static Repository CloneLocal(string source, string destination, string? revision, bool bare,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (repo, url) = OpenLocal(source);
        var head = repo.FindReference("HEAD") ?? throw new InvalidDataException("Missing source HEAD.");
        var refs = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
        foreach (var reference in repo.EnumerateReferences(cancellationToken))
        {
            if (CloneSelection.Include(reference.Name))
                refs.Add(reference.Name, reference.Id ?? throw new InvalidDataException("Dangling source ref."));
        }
        var input = CloneSelection.Select(url, new(repo.Format, refs, head.Id, head.SymbolicTarget, []), revision);
        using var stage = new CloneDirectory(repo, destination);
        var clone = input.Initialize(stage, bare);
        input.CopyObjects(repo, clone, cancellationToken);
        return FinishClone(clone, stage, input, cancellationToken);
    }

    private static Repository FinishClone(Repository clone, CloneDirectory stage, CloneSelection input,
        CancellationToken cancellationToken)
    {
        bool bare = clone.IsBare;
        var selected = input.Branch == null ? clone.Peel(input.Tip!.Value, GitObjectKind.Commit, cancellationToken) : input.Tip;
        var changes = new List<GitReferenceUpdate>();
        if (bare) clone.SetConfigValues("remote", "origin", "url", [input.Url]);
        else
        {
            clone.AddRemote("origin", input.Url);
            if (OperatingSystem.IsWindows()) clone.SetConfigValues("core", null, "symlinks", ["false"]);
            if (input.Branch is { } branch)
            {
                clone.SetConfigValues("branch", branch, "remote", ["origin"]);
                clone.SetConfigValues("branch", branch, "merge", ["refs/heads/" + branch]);
                if (input.Tip is { } id) changes.Add(new("refs/heads/" + branch, null, new(id)));
            }
            if (input.DefaultBranch is { } name && input.Refs.ContainsKey("refs/heads/" + name))
                changes.Add(new("refs/remotes/origin/HEAD", null, new("refs/remotes/origin/" + name)));
        }
        foreach (var (name, id) in input.Refs)
        {
            string target = !bare && name.StartsWith("refs/heads/", StringComparison.Ordinal)
                ? "refs/remotes/origin/" + name["refs/heads/".Length..] : name;
            changes.Add(new(target, null, new(id)));
        }

        if (input.Branch == null)
            changes.Add(new("HEAD", clone.FindReference("HEAD")!.Value, new(selected!.Value)));
        clone._refs.Update(clone, changes, null, "", cancellationToken);
        if (!bare && selected is { } tip) WorktreeWriter.Populate(clone, tip, cancellationToken);
        return stage.Publish(cancellationToken);
    }

    private static (Repository Repository, string Url) OpenLocal(string source, string? relativeTo = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        string path, url;
        if (source.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(source, UriKind.Absolute, out var uri) || !uri.IsFile ||
                uri.Host.Length != 0 && !uri.Host.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
                uri.Query.Length != 0 || uri.Fragment.Length != 0 || uri.UserInfo.Length != 0)
                throw new ArgumentException("Expected a local file URL.", nameof(source));
            path = new UriBuilder(uri) { Host = "" }.Uri.LocalPath;
            if (!Path.IsPathFullyQualified(path)) throw new ArgumentException("Expected an absolute local path.", nameof(source));
            url = source;
        }
        else
        {
            if (source.Contains("://", StringComparison.Ordinal))
                throw new NotSupportedException("Only local paths and file URLs are supported.");
            if (!Path.IsPathFullyQualified(source) && source.Contains(':'))
                throw new NotSupportedException("A local filesystem path is required.");
            path = url = relativeTo == null ? Path.GetFullPath(source) : Path.GetFullPath(source, relativeTo);
        }
        if (source.StartsWith(@"\\", StringComparison.Ordinal) || source.StartsWith("//", StringComparison.Ordinal) ||
            path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            throw new NotSupportedException("Network paths are unsupported.");
        path = Path.TrimEndingDirectorySeparator(path);
        var repo = Repository.Open(path);
        var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        if (!path.Equals(repo.GitDirectory, comparison) && !path.Equals(repo.WorkingDirectory, comparison) &&
            !path.Equals(repo.CommonDirectory, comparison) && !File.Exists(path))
            throw new DirectoryNotFoundException("The source must identify the repository root.");
        return (repo, url);
    }

    private sealed record CloneSelection(string Url, GitObjectFormat Format, Dictionary<string, ObjectId> Refs,
        string? Branch, string? DefaultBranch, ObjectId? Tip)
    {
        internal Repository Initialize(CloneDirectory stage, bool bare) => Init(stage.StagingPath, new RepositoryInitOptions
        {
            Bare = bare,
            InitialBranch = Branch ?? "main",
            Format = Format
        });

        internal static bool Include(string name) => name.StartsWith("refs/heads/", StringComparison.Ordinal) ||
            name.StartsWith("refs/tags/", StringComparison.Ordinal);

        internal static CloneSelection Select(string url, RemoteRefs source, string? revision)
        {
            var refs = source.Refs.Where(r => Include(r.Key)).ToDictionary(StringComparer.Ordinal);
            const string heads = "refs/heads/";
            string? initial = source.HeadTarget is { } target && target.StartsWith(heads, StringComparison.Ordinal)
                ? target[heads.Length..] : null;
            if (revision == null || revision == "HEAD")
            {
                if (initial != null)
                {
                    if (refs.TryGetValue(heads + initial, out var current))
                        return new(url, source.Format, refs, initial, initial, current);
                    if (source.Head != null) throw new IOException("The source branch changed while reading references.");
                }
                if (source.Head == null) initial ??= "main";
                return new(url, source.Format, refs, initial, initial, source.Head);
            }

            bool full = revision.StartsWith("refs/", StringComparison.Ordinal);
            string branch = full ? revision : heads + revision;
            if (branch.StartsWith(heads, StringComparison.Ordinal) && refs.TryGetValue(branch, out var branchId))
                return new(url, source.Format, refs, branch[heads.Length..], initial, branchId);
            string tag = full ? revision : "refs/tags/" + revision;
            if (refs.TryGetValue(tag, out var tagId))
                return new(url, source.Format, refs, null, initial, tagId);
            if (!ObjectId.TryParse(revision, out var exact) || exact.Format != source.Format)
                throw new KeyNotFoundException("No matching source branch, tag or full object ID.");
            return new(url, source.Format, refs, null, initial, exact);
        }

        internal void CopyObjects(Repository repository, Repository destination, CancellationToken token)
        {
            var shallow = repository._refs.ReadShallow(token);
            IEnumerable<ObjectId> roots = Refs.Values;
            if (Tip is { } id) roots = roots.Append(id);
            using var pack = new IncomingPack(destination);
            var visited = repository.VisitObjects(roots, shallow, obj => pack.Add(obj, token), token);
            pack.Prepare(token);
            pack.Publish(token);
            var boundaries = shallow.Where(visited.ContainsKey).ToArray();
            if (boundaries.Length == 0) return;
            using var file = new GitLockFile(Path.Combine(destination.CommonDirectory, "shallow"));
            foreach (var item in boundaries)
            {
                token.ThrowIfCancellationRequested();
                file.Content.Write(System.Text.Encoding.ASCII.GetBytes(item + "\n"));
            }
            file.Commit(overwrite: false);
        }
    }
}
