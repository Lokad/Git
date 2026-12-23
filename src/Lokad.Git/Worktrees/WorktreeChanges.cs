namespace Lokad.Git;

/// <summary>A staged change, local edit or untracked path blocks a worktree operation.</summary>
public sealed class GitWorktreeConflictException : InvalidOperationException
{
    internal GitWorktreeConflictException(string name) : base($"A working tree or index change at '{name}' blocks the operation.") =>
        Path = new GitPath(name);

    /// <summary>The first conflicting path.</summary>
    public GitPath Path { get; }
}

// Prepare all replacement files in private storage and inspect every affected
// path before touching the visible tree. Never recursively delete a directory.
internal sealed class WorktreeChanges(Repository repo, WorktreePaths paths, CancellationToken token,
    Dictionary<GitTreeEntry, IndexStat>? stats = null) : IDisposable
{
    private readonly string _stage = Path.Combine(repo.GitDirectory, "checkout-" + Guid.NewGuid().ToString("N"));
    private readonly Dictionary<string, DiskKind> _remove = new(paths.Comparer);
    private readonly HashSet<string> _prune = new(paths.Comparer);
    private readonly List<(string Name, string? Source)> _put = [];
    private bool _created;

    internal IReadOnlyList<GitIndexEntry> Prepare(ObjectId? current, ObjectId target, GitIndexEntry[] index, bool hard)
    {
        bool conflicted = index.Any(e => e.Stage != GitIndexStage.Resolved);
        if (conflicted && !hard)
            throw new InvalidOperationException("Resolve index conflicts before switching branches.");
        var files = conflicted ? index.DistinctBy(e => e.Path) : index;
        // Validate every name, but checkout only needs changed entries and
        // the attribute files governing their conversion.
        Dictionary<GitPath, GitChange>? changed = hard ? null : [];
        var result = changed == null ? ResetIndex(target, index) : CheckoutIndex(current, target, index, changed);
        var staged = paths.Validate(files.Select(e => e.File), token, changed);
        var next = staged;
        if (result != index)
        {
            // Content edits cannot introduce a path collision or a new symlink.
            if (changed != null && changed.Values.All(c => c.Kind == GitChangeKind.Modified))
            {
                next = new(staged.Count, paths.Comparer);
                foreach (var (name, entry) in staged)
                {
                    token.ThrowIfCancellationRequested();
                    next.Add(name, changed.TryGetValue(entry.Path, out var change) ? change.After!.Value : entry);
                }
            }
            else next = paths.Validate(result.Select(e => e.File), token, changed);
        }

        // A change of attributes can change the bytes of an unchanged blob.
        if (stats != null && staged != next && staged.Keys.Concat(next.Keys).Any(name =>
            paths.Comparer.Equals(Path.GetFileName(name), ".gitattributes") &&
            staged.GetValueOrDefault(name) != next.GetValueOrDefault(name)))
            stats.Clear();
        PrepareFiles(staged, next, hard);
        return result;
    }

    private IReadOnlyList<GitIndexEntry> ResetIndex(ObjectId target, GitIndexEntry[] index)
    {
        // Keep the index until the first mismatch, including a conflict stage.
        using var tree = repo.EnumerateFiles(target, token).GetEnumerator();
        int i = 0;
        while (tree.MoveNext())
        {
            if (i == index.Length || index[i] != new GitIndexEntry(tree.Current))
            {
                var result = new List<GitIndexEntry>(index.Length);
                result.AddRange(index.AsSpan(0, i));
                do result.Add(new(tree.Current)); while (tree.MoveNext());
                return result;
            }
            i++;
        }
        return i == index.Length ? index : index[..i];
    }

    private IReadOnlyList<GitIndexEntry> CheckoutIndex(ObjectId? current, ObjectId target, GitIndexEntry[] index,
        Dictionary<GitPath, GitChange> changed)
    {
        // Both inputs are in Git byte order. Carry staged edits outside
        // the diff, including edits in subtrees with identical tree IDs.
        List<GitIndexEntry>? result = null;
        int i = 0;
        foreach (var change in repo.Compare(current, target, cancellationToken: token))
        {
            changed.Add(change.Path, change);
            result ??= new(index.Length);
            int start = i;
            while (i < index.Length && index[i].Path.CompareTo(change.Path) < 0) i++;
            result.AddRange(index.AsSpan(start, i - start));
            GitTreeEntry? existing = i < index.Length && index[i].Path == change.Path ? index[i++].File : null;
            if (existing != change.Before && existing != change.After)
                throw new GitWorktreeConflictException(WorktreePaths.Name(change.Path));
            if (change.After is { } incoming) result.Add(new(incoming));
        }
        if (result == null) return index;
        result.AddRange(index.AsSpan(i));
        return result;
    }

    internal void PrepareFiles(Dictionary<string, GitTreeEntry> staged,
        Dictionary<string, GitTreeEntry> next, bool hard, string? only = null)
    {
        using var cursor = repo.OpenCursor();
        var oldAttributes = hard ? null : new WorktreeAttributes(repo, paths, staged, token);
        var old = oldAttributes == null ? null : new WorktreeWriter(repo, paths, oldAttributes, cursor);
        var writer = new WorktreeWriter(repo, paths, new WorktreeAttributes(repo, paths, next, token), cursor);
        var keep = new HashSet<string>(paths.Comparer);
        foreach (var (name, entry) in staged)
        {
            token.ThrowIfCancellationRequested();
            if (only != null && !paths.Comparer.Equals(only, name)) continue;
            var incoming = next.GetValueOrDefault(name);
            if (!hard && incoming == entry) continue;
            if (hard && entry == incoming && stats != null && stats.TryGetValue(entry, out var cached) &&
                paths.MatchesIndex(name, entry, cached))
            {
                keep.Add(name);
                continue;
            }
            var kind = Inspect(name);
            if (kind == DiskKind.Missing) continue;
            if (kind == DiskKind.Directory)
            {
                if (entry.Mode != GitFileMode.GitLink) throw new GitWorktreeConflictException(name);
                if (incoming == default && !Directory.EnumerateFileSystemEntries(paths.Full(name)).Any()) _prune.Add(name);
                continue;
            }
            if (hard && incoming.Path == entry.Path && writer.Matches(name, incoming, kind, token, stats))
            {
                keep.Add(name);
                continue;
            }
            if (old != null && !old.Matches(name, entry, kind, token))
                throw new GitWorktreeConflictException(name);
            _remove.Add(name, kind);
            for (int i = name.LastIndexOf('/'); i > 0; i = name.LastIndexOf('/', i - 1))
                if (!_prune.Add(name[..i])) break;
        }
        foreach (var (name, entry) in next)
        {
            token.ThrowIfCancellationRequested();
            if (only != null && !paths.Comparer.Equals(only, name)) continue;
            if (hard ? keep.Contains(name) : entry == staged.GetValueOrDefault(name)) continue;
            var kind = Inspect(name);
            if (kind == DiskKind.Directory)
            {
                if (entry.Mode == GitFileMode.GitLink)
                {
                    _prune.Remove(name);
                    continue;
                }
                CheckDirectory(name, 0);
            }
            else if (kind != DiskKind.Missing && !_remove.ContainsKey(name))
                throw new GitWorktreeConflictException(name);

            string? source = null;
            if (entry.Mode != GitFileMode.GitLink)
            {
                if (!_created)
                {
                    Repository.EnsureDirectory(_stage);
                    _created = true;
                }
                source = Path.Combine(_stage, Path.GetRandomFileName());
                writer.Create(name, entry, source, token);
                if (stats != null && entry.Mode is GitFileMode.Regular or GitFileMode.Executable)
                    stats[entry] = IndexStat.FromFile(source);
            }
            _put.Add((name, source));
        }
    }

    private DiskKind Inspect(string name)
    {
        for (int i = name.IndexOf('/'); i > 0; i = name.IndexOf('/', i + 1))
        {
            string parent = name[..i];
            var kind = paths.Kind(parent);
            if (kind == DiskKind.Missing || _remove.ContainsKey(parent)) return DiskKind.Missing;
            if (kind != DiskKind.Directory || paths.Nested(parent)) throw new GitWorktreeConflictException(parent);
        }
        return paths.Kind(name);
    }

    private void CheckDirectory(string name, int depth)
    {
        if (depth > 512 || paths.Nested(name)) throw new GitWorktreeConflictException(name);
        foreach (var entry in Directory.EnumerateFileSystemEntries(paths.Full(name)))
        {
            token.ThrowIfCancellationRequested();
            string child = name + "/" + Path.GetFileName(entry);
            if (_remove.ContainsKey(child)) continue;
            if (paths.Kind(child) != DiskKind.Directory) throw new GitWorktreeConflictException(child);
            CheckDirectory(child, depth + 1);
        }
        _prune.Add(name);
    }

    internal void Apply(List<GitPath> changed, Action<string>? before)
    {
        foreach (var (name, kind) in _remove)
        {
            token.ThrowIfCancellationRequested();
            before?.Invoke(name);
            paths.CheckParents(name);
            if (paths.Kind(name) != kind) throw new GitWorktreeConflictException(name);
            paths.Delete(name, kind);
            changed.Add(new GitPath(name));
        }
        foreach (string name in _prune.OrderByDescending(n => n.Length))
        {
            token.ThrowIfCancellationRequested();
            paths.CheckParents(name);
            if (paths.Kind(name) == DiskKind.Directory && !Directory.EnumerateFileSystemEntries(paths.Full(name)).Any())
            {
                Directory.Delete(paths.Full(name));
                changed.Add(new GitPath(name));
            }
        }
        foreach (var (name, source) in _put)
        {
            token.ThrowIfCancellationRequested();
            before?.Invoke(name);
            for (int i = name.IndexOf('/'); i > 0; i = name.IndexOf('/', i + 1))
            {
                string parent = name[..i];
                if (paths.Kind(parent) == DiskKind.Missing)
                {
                    Repository.EnsureDirectory(paths.Full(parent));
                    changed.Add(new GitPath(parent));
                }
                else if (paths.Kind(parent) != DiskKind.Directory || paths.Nested(parent))
                    throw new GitWorktreeConflictException(parent);
            }
            if (paths.Kind(name) != DiskKind.Missing) throw new GitWorktreeConflictException(name);
            if (source == null) Repository.EnsureDirectory(paths.Full(name));
            else File.Move(source, paths.Full(name));
            changed.Add(new GitPath(name));
        }
    }

    public void Dispose()
    {
        if (_created) Directory.Delete(_stage, recursive: true);
    }
}
