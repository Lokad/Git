namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Restores a tracked working file from the index. With staged set, restores
    /// the index entry from HEAD and leaves the working file alone.</summary>
    public void Restore(GitPath path, bool staged = false, string? expectedOrigin = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string name = WorktreePaths.Name(path);
        using var configLock = new GitLockFile(Path.Combine(CommonDirectory, "config"));
        var repo = WorkingCopy(!staged, expectedOrigin);
        var paths = new WorktreePaths(repo);
        using var index = new GitLockFile(IndexPath);
        var (entries, version) = repo.ReadIndexForUpdate(cancellationToken);
        if (staged)
        {
            var original = repo.HeadEntry(path, cancellationToken);
            if (original == null && !entries.Any(e => e.Path == path)) throw new FileNotFoundException();
            repo.ReplaceIndexEntry(index, paths, version, entries, path, original, cancellationToken);
            index.Commit(overwrite: true);
            return;
        }

        var files = paths.Validate(entries.Where(e => e.Stage == 0).Select(e => e.File), cancellationToken);
        if (!files.TryGetValue(name, out var file) || file.Path != path)
            throw new InvalidOperationException("Restore requires a resolved index entry.");
        if (file.Mode == GitFileMode.GitLink || paths.Inspect(name) == DiskKind.Directory)
            throw new GitCheckoutConflictException(name);
        using var plan = new WorktreeChanges(repo, paths, cancellationToken);
        plan.PrepareFiles(files, files, hard: true, only: name);
        var changed = new List<GitPath>();
        try { plan.Apply(changed, null); }
        catch (Exception error) when (changed.Count > 0) { throw new GitWorktreeException(changed, error); }
    }

    /// <summary>Removes a resolved file from the index and, unless cached, the working tree.
    /// Refuses to discard local changes. Deletion in a clone requires its effective origin.</summary>
    public void Remove(GitPath path, bool cached = false, string? expectedOrigin = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string name = WorktreePaths.Name(path);
        using var configLock = new GitLockFile(Path.Combine(CommonDirectory, "config"));
        var repo = WorkingCopy(!cached, expectedOrigin);
        var paths = new WorktreePaths(repo);
        using var index = new GitLockFile(IndexPath);
        var (entries, version) = repo.ReadIndexForUpdate(cancellationToken);
        var files = paths.Validate(entries.Where(e => e.Stage == 0).Select(e => e.File), cancellationToken);
        if (!files.TryGetValue(name, out var file) || file.Path != path)
            throw new InvalidOperationException("Remove requires a resolved index entry.");
        var kind = paths.Inspect(name);
        if (kind == DiskKind.Directory || file.Mode == GitFileMode.GitLink)
            throw new GitCheckoutConflictException(name);
        var reader = new WorktreeReader(repo, paths, new(repo, paths, files, cancellationToken, preferWorking: true));
        bool modified = repo.HeadEntry(path, cancellationToken) != file;
        bool dirty = reader.Read(name, file, false, cancellationToken) != file;
        if (cached ? modified && dirty : modified || dirty && kind != DiskKind.Missing)
            throw new GitCheckoutConflictException(name);
        repo.ReplaceIndexEntry(index, paths, version, entries, path, null, cancellationToken);
        bool delete = !cached && kind != DiskKind.Missing;
        if (delete)
        {
            paths.CheckParents(name);
            if (paths.Kind(name) != kind) throw new GitCheckoutConflictException(name);
            paths.Delete(name, kind);
        }
        try { index.Commit(overwrite: true); }
        catch (Exception error) when (delete) { throw new GitWorktreeException([path], error); }
    }

    /// <summary>Moves a tracked file into an existing directory and stages its new name.
    /// Carries unstaged edits and refuses to overwrite an existing destination.</summary>
    public void Move(GitPath source, GitPath destination, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string from = WorktreePaths.Name(source), to = WorktreePaths.Name(destination);
        var repo = WorkingCopy(false, null);
        var paths = new WorktreePaths(repo);
        using var index = new GitLockFile(IndexPath);
        var (entries, version) = repo.ReadIndexForUpdate(cancellationToken);
        var files = paths.Validate(entries.DistinctBy(e => e.Path).Select(e => e.File), cancellationToken);
        paths.CheckParents(from);
        paths.CheckParents(to);
        if (!files.TryGetValue(from, out var file) || file.Path != source || file.Mode == GitFileMode.GitLink ||
            entries.Any(e => e.Path == source && e.Stage != 0) || paths.Kind(from) is DiskKind.Directory or DiskKind.Missing)
            throw new GitCheckoutConflictException(from);
        if (files.ContainsKey(to) || paths.Kind(to) != DiskKind.Missing) throw new GitCheckoutConflictException(to);
        repo.ReplaceIndexEntry(index, paths, version, entries, source, file with { Path = destination }, cancellationToken);
        paths.CheckParents(from);
        paths.CheckParents(to);
        File.Move(paths.Full(from), paths.Full(to));
        try { index.Commit(overwrite: true); }
        catch (Exception error) { throw new GitWorktreeException([source, destination], error); }
    }

    private GitTreeEntry? HeadEntry(GitPath path, CancellationToken token)
    {
        var head = FindReference("HEAD") ?? throw new InvalidDataException("Missing HEAD.");
        return head.Id is { } id ? FindEntry(id, path, token) : null;
    }

    private void ReplaceIndexEntry(GitLockFile index, WorktreePaths paths, int version, IReadOnlyList<GitIndexEntry> entries,
        GitPath path, GitTreeEntry? replacement, CancellationToken token)
    {
        var next = entries.Where(e => e.Path != path).ToList();
        if (replacement is { } file) next.Add(new(file));
        paths.Validate(next.DistinctBy(e => e.Path).Select(e => e.File), token);
        WorktreeIndex.Write(index.Content, Format, next.OrderBy(e => e.Path).ThenBy(e => e.Stage).ToArray(), token, version);
        index.Prepare();
        token.ThrowIfCancellationRequested();
    }
}
