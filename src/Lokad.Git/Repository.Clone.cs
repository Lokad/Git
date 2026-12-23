namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Clones a local path or file URL into an absent or empty destination.
    /// A branch selects symbolic HEAD. A tag or full commit ID detaches HEAD.
    /// Set bare to keep branches directly under refs/heads/ and skip checkout.</summary>
    public static Repository Clone(string source, string destination, string? revision = null,
        bool bare = false, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var (repo, url) = OpenLocal(source);
        var head = repo.FindReference("HEAD", cancellationToken) ?? throw new InvalidDataException("Missing source HEAD.");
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

    /// <summary>Clones a local, HTTPS or SSH repository. Network clones require Git protocol v2.
    /// The destination, revision and bare options have the same meaning as in <see cref="Clone"/>.</summary>
    /// <remarks>Enable <see cref="GitTransferOptions.VerifyCloneConnectivity"/> to check the
    /// complete selected history of a network clone before publication.</remarks>
    public static async Task<Repository> CloneAsync(string source, string destination, string? revision = null,
        bool bare = false, GitTransferOptions? transfer = null, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(source);
        cancellationToken.ThrowIfCancellationRequested();
        var connection = await IGitConnection.OpenAsync(source, transfer, cancellationToken).ConfigureAwait(false);
        if (connection == null) return Clone(source, destination, revision, bare, cancellationToken);
        await using var lifetime = connection.ConfigureAwait(false);
        try
        {
            var protocol = new UploadPack(connection);
            var remote = await protocol.DiscoverAsync(cancellationToken).ConfigureAwait(false);
            var input = CloneSelection.Select(source, remote, revision);
            using var stage = new CloneDirectory(null, destination);
            var clone = input.Initialize(stage, bare);
            var options = new GitFetchOptions { Tags = GitFetchTags.None, WriteFetchHead = false };
            var selection = new FetchSelection(input.Refs, input.Tip, options);
            await clone.ReceiveFetchAsync(connection, protocol, remote, selection, null, options, transfer?.Progress,
                cancellationToken, verifyCloneConnectivity: transfer?.VerifyCloneConnectivity == true)
                .ConfigureAwait(false);
            return FinishClone(clone, stage, input, cancellationToken);
        }
        catch (EndOfStreamException) when (connection is SshConnection)
        {
            await connection.CompleteAsync(cancellationToken).ConfigureAwait(false);
            throw;
        }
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
            changes.Add(new("HEAD", clone.FindReference("HEAD", cancellationToken)!.Value, new(selected!.Value)));
        using (var transaction = new MetadataTransaction())
        {
            clone._refs.StageUpdates(transaction, clone, changes, null, "", cancellationToken, initial: true);
            transaction.Publish(cancellationToken);
        }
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
            var selection = new FetchSelection(Refs, Tip, new() { Tags = GitFetchTags.None });
            if (shallow.Count == 0 && TryCopyPack(repository, destination, selection.Wants.Values, token)) return;
            using var pack = new IncomingPack(destination);
            var visited = repository.VisitObjects(selection.Wants.Values, ObjectWalk.Reachable, obj => pack.Add(obj, token),
                token, shallow);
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

        // A fresh mirror commonly has a single self-contained pack. Build
        // a new index and verify the selected graph in the private copy.
        // Fall back to selective encoding if the pack contains extra objects.
        private static bool TryCopyPack(Repository source, Repository destination, IEnumerable<ObjectId> roots,
            CancellationToken token)
        {
            string objects = Path.Combine(source.CommonDirectory, "objects");
            string directory = Path.Combine(objects, "pack");
            if (!Directory.Exists(directory) ||
                Directory.EnumerateDirectories(objects).Any(d => Path.GetFileName(d).Length == 2)) return false;
            EnsureRegular(directory);
            var paths = Directory.EnumerateFiles(directory, "pack-*.idx").Take(2).ToArray();
            if (paths.Length != 1) return false;
            string path = paths[0];
            string data = Path.ChangeExtension(path, ".pack");
            EnsureRegular(path);
            EnsureRegular(data);
            using var file = RepositoryFile.OpenRead(path);
            var index = new PackIndex(file, source.Format, PackStore.CacheLimit, token);
            string name = Path.GetFileName(path);
            if (index.Count == 0 || !index.MatchesName(name)) return false;
            using var input = new FileStream(RepositoryFile.OpenRead(data), FileAccess.Read);
            index.ValidatePack(input);
            using var copy = new IncomingPack(destination);
            copy.Import(input, Convert.FromHexString(name[5..^4]),
                index.Find("", token).Select((id, i) => (id, index.Offset(i))), token);
            copy.Prepare(token);
            using (var cursor = new PackStore.Cursor(copy.VerifiedStore!))
            {
                GitObject? Find(ObjectId id) => cursor.TryReadActiveOrCached(id, token) ?? cursor.TryRead(id, token);
                var visited = destination.VisitObjects(roots, ObjectWalk.Reachable, null, token, quarantine: Find);
                if (visited.Count != copy.Count) return false;
            }
            copy.Publish(token);
            return true;
        }
    }
}
