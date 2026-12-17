using System.Security.Cryptography;

namespace Lokad.Git;

// Read the bytes Git would store, independent of stat cache timestamps.
internal sealed class WorktreeReader(Repository repo, WorktreePaths paths, WorktreeAttributes attributes)
{
    internal GitTreeEntry? Read(string name, GitTreeEntry? previous, bool write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var kind = paths.Inspect(name);
        if (kind == DiskKind.Missing) return null;
        if (kind == DiskKind.Directory)
        {
            if (previous?.Mode == GitFileMode.GitLink) return previous;
            if (paths.Nested(name)) throw new GitCheckoutConflictException(name);
            return null;
        }

        string path = paths.Full(name);
        if (kind == DiskKind.Link)
        {
            var target = new FileInfo(path).LinkTarget ?? throw new IOException("Cannot read symbolic link.");
            using var link = new MemoryStream(WorktreePaths.Utf8.GetBytes(target));
            if (write)
            {
                WorktreePaths.LinkTarget(link, name);
                link.Position = 0;
            }
            return FileEntry(link, GitFileMode.SymbolicLink);
        }

        var mode = GitFileMode.Regular;
        if (!paths.Symlinks && previous?.Mode == GitFileMode.SymbolicLink) mode = GitFileMode.SymbolicLink;
        else if (!OperatingSystem.IsWindows() && paths.FileMode
            ? File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute)
            : previous?.Mode == GitFileMode.Executable)
            mode = GitFileMode.Executable;

        using var disk = File.OpenRead(path);
        long length = disk.Length;
        var conversion = mode == GitFileMode.SymbolicLink ? default : attributes.For(name, token);
        using var normalized = conversion.Clean(disk, repo, previous, token);
        var entry = FileEntry(normalized ?? disk, mode);
        if (disk.Length != length) throw new IOException("Working file changed length while reading.");
        return entry;

        GitTreeEntry FileEntry(Stream content, GitFileMode fileMode)
        {
            using var hash = IncrementalHash.CreateHash(repo.Format.HashAlgorithm());
            Span<byte> header = stackalloc byte[32];
            hash.AppendData(header[..GitObject.WriteHeader(header, GitObjectKind.Blob, content.Length)]);
            GitObject.CopyAndHash(content, Stream.Null, content.Length, hash, token);
            var id = new ObjectId(hash.GetHashAndReset());
            if (write && id != previous?.Id)
            {
                content.Position = 0;
                repo.WriteObject(GitObjectKind.Blob, content, content.Length, id, token);
            }
            return new(previous?.Path ?? new GitPath(name), fileMode, id);
        }
    }
}
