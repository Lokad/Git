namespace Lokad.Git;

internal sealed class WorktreeWriter(Repository repo, WorktreePaths paths, WorktreeAttributes attributes)
{
    // Only for a newly initialized directory still private to the clone.
    internal static void Populate(Repository repository, ObjectId tip, CancellationToken token)
    {
        var paths = new WorktreePaths(repository);
        var entries = paths.Validate(repository.EnumerateFiles(tip, token), token);
        var attributes = new WorktreeAttributes(repository, paths, entries, token);
        var writer = new WorktreeWriter(repository, paths, attributes);
        using var index = new GitLockFile(Path.Combine(repository.GitDirectory, "index"));
        WorktreeIndex.Write(index.Content, repository.Format, entries.Values.Select(x => new IndexEntry(x)).ToArray(), token);
        foreach (var (name, file) in entries)
        {
            token.ThrowIfCancellationRequested();
            string path = paths.Full(name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            writer.Create(name, file, path, token);
        }
        index.Commit(overwrite: false);
    }

    internal void Create(string name, GitTreeEntry entry, string destination, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (entry.Mode == GitFileMode.GitLink)
        {
            Repository.EnsureDirectory(destination);
            return;
        }

        using var stream = repo.OpenBlob(entry.Id, token);
        if (entry.Mode == GitFileMode.SymbolicLink && paths.Symlinks)
        {
            File.CreateSymbolicLink(destination, WorktreePaths.LinkTarget(stream, name));
            return;
        }
        var conversion = entry.Mode == GitFileMode.SymbolicLink ? default : attributes.For(name, token);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write };
        if (!OperatingSystem.IsWindows() && entry.Mode == GitFileMode.Executable)
            options.UnixCreateMode = (UnixFileMode)0x1ff;
        using var output = new FileStream(destination, options);
        conversion.Checkout(stream, output, token);
    }
}
