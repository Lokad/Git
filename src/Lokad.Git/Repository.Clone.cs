namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Clones a local path or file URL into a new independent bare repository.
    /// The destination must be absent or empty. A branch selects symbolic HEAD.
    /// A tag or full commit ID selects detached HEAD.</summary>
    public static Repository CloneBare(string source, string destination, string? revision = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var input = LocalSource.Open(source, revision, cancellationToken);
        using var stage = new CloneDirectory(input.Repository, destination);
        var clone = Init(stage.StagingPath, new RepositoryInitOptions
        {
            Bare = true,
            InitialBranch = input.Branch ?? "main",
            Format = input.Repository.Format
        });
        clone.SetConfigValues("remote", "origin", "url", [input.Url]);
        input.CopyObjects(clone, cancellationToken);
        var changes = input.Refs.Select(r => new GitReferenceUpdate(r.Key, null, new(r.Value))).ToList();
        if (input.Branch == null)
            changes.Add(new("HEAD", clone.FindReference("HEAD")!.Value, new(input.Tip!.Value)));
        clone._refs.Update(clone, changes, null, "", cancellationToken);
        return stage.Publish(cancellationToken);
    }

    private sealed record LocalSource(Repository Repository, string Url, Dictionary<string, ObjectId> Refs,
        string? Branch, ObjectId? Tip)
    {
        internal static LocalSource Open(string source, string? revision, CancellationToken token)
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
                path = url = Path.GetFullPath(source);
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
            var visited = Repository.VisitObjects(roots, shallow, obj =>
                destination.WriteObject(obj.Kind, obj.Content, obj.Length, obj.Id, token), token);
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
