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

    private static Repository CloneLocal(string source, string destination, string? revision, bool bare,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var input = LocalSource.Open(source, revision, cancellationToken);
        using var stage = new CloneDirectory(input.Repository, destination);
        var clone = Init(stage.StagingPath, new RepositoryInitOptions
        {
            Bare = bare,
            InitialBranch = input.Branch ?? "main",
            Format = input.Repository.Format
        });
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
            if (input.Repository._refs.HeadBranch() is { } name && input.Refs.ContainsKey("refs/heads/" + name))
                changes.Add(new("refs/remotes/origin/HEAD", null, new("refs/remotes/origin/" + name)));
        }
        foreach (var (name, id) in input.Refs)
        {
            string target = !bare && name.StartsWith("refs/heads/", StringComparison.Ordinal)
                ? "refs/remotes/origin/" + name["refs/heads/".Length..] : name;
            changes.Add(new(target, null, new(id)));
        }
        input.CopyObjects(clone, cancellationToken);
        if (input.Branch == null)
            changes.Add(new("HEAD", clone.FindReference("HEAD")!.Value, new(input.Tip!.Value)));
        clone._refs.Update(clone, changes, null, "", cancellationToken);
        if (!bare && input.Tip is { } tip) WorktreeWriter.Populate(clone, tip, cancellationToken);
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

    private sealed record LocalSource(Repository Repository, string Url, Dictionary<string, ObjectId> Refs,
        string? Branch, ObjectId? Tip)
    {
        internal static LocalSource Open(string source, string? revision, CancellationToken token)
        {
            var (repo, url) = OpenLocal(source);
            var refs = new Dictionary<string, ObjectId>(StringComparer.Ordinal);
            foreach (var reference in repo._refs.Enumerate(token))
            {
                if (reference.Name.StartsWith("refs/heads/", StringComparison.Ordinal) ||
                    reference.Name.StartsWith("refs/tags/", StringComparison.Ordinal))
                    refs.Add(reference.Name, reference.Id ?? throw new InvalidDataException("Dangling source ref."));
            }

            const string heads = "refs/heads/";
            if (revision == null || revision == "HEAD")
            {
                var head = repo.FindReference("HEAD") ?? throw new InvalidDataException("Missing source HEAD.");
                if (head.SymbolicTarget is { } target && target.StartsWith(heads, StringComparison.Ordinal))
                {
                    if (refs.TryGetValue(target, out var current)) return new(repo, url, refs, target[heads.Length..], current);
                    if (head.Id == null) return new(repo, url, refs, target[heads.Length..], null);
                    throw new IOException("The source branch changed while reading references.");
                }
                if (head.Id is not { } id) throw new InvalidDataException("Unresolved source HEAD.");
                return new(repo, url, refs, null, repo.Peel(id, GitObjectKind.Commit, token));
            }

            bool full = revision.StartsWith("refs/", StringComparison.Ordinal);
            string branch = full ? revision : heads + revision;
            if (branch.StartsWith(heads, StringComparison.Ordinal) && refs.TryGetValue(branch, out var branchId))
                return new(repo, url, refs, branch[heads.Length..], branchId);
            string tag = full ? revision : "refs/tags/" + revision;
            if (refs.TryGetValue(tag, out var tagId))
                return new(repo, url, refs, null, repo.Peel(tagId, GitObjectKind.Commit, token));
            if (!ObjectId.TryParse(revision, out var exact) || exact.Format != repo.Format)
                throw new KeyNotFoundException("No matching source branch, tag or full object ID.");
            return new(repo, url, refs, null, repo.Peel(exact, GitObjectKind.Commit, token));
        }

        internal void CopyObjects(Repository destination, CancellationToken token)
        {
            var shallow = Repository._refs.ReadShallow(token);
            IEnumerable<ObjectId> roots = Refs.Values;
            if (Tip is { } id) roots = roots.Append(id);
            using var pack = new IncomingPack(destination);
            var visited = Repository.VisitObjects(roots, shallow, obj => pack.Add(obj, token), token);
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
