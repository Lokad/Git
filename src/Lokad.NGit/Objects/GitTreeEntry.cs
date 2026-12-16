namespace Lokad.NGit;

/// <summary>Canonical mode bits stored in a Git tree.</summary>
public enum GitFileMode
{
    /// <summary>040000</summary>
    Directory = 0x4000,
    /// <summary>100644</summary>
    Regular = 0x81A4,
    /// <summary>100755</summary>
    Executable = 0x81ED,
    /// <summary>120000</summary>
    SymbolicLink = 0xA000,
    /// <summary>160000</summary>
    GitLink = 0xE000
}

/// <summary>One tree entry with its relative path, mode and object ID.</summary>
public readonly record struct GitTreeEntry(GitPath Path, GitFileMode Mode, ObjectId Id)
{
    /// <summary>The object type implied by the mode. Gitlinks name commits in a different repository.</summary>
    public GitObjectKind Kind => Mode switch
    {
        GitFileMode.Directory => GitObjectKind.Tree,
        GitFileMode.GitLink => GitObjectKind.Commit,
        _ => GitObjectKind.Blob
    };

    // Git orders a directory as if it had a trailing slash.
    internal int CompareName(GitTreeEntry other)
    {
        var left = Path.Bytes;
        var right = other.Path.Bytes;
        int n = Math.Min(left.Length, right.Length);
        int order = left[..n].SequenceCompareTo(right[..n]);
        if (order != 0) return order;
        int a = left.Length > n ? left[n] : Mode == GitFileMode.Directory ? '/' : 0;
        int b = right.Length > n ? right[n] : other.Mode == GitFileMode.Directory ? '/' : 0;
        return a - b;
    }
}

// Keep only the encoded directory and its current entry while walking trees.
internal sealed class GitTree(byte[] data, GitObjectFormat format)
{
    internal int Length => data.Length;
    private int _offset;
    private GitTreeEntry? _previous;
    private HashSet<GitPath>? _possibleConflicts;

    internal GitTreeEntry? Next(CancellationToken token)
    {
        if (_offset == data.Length) return null;
        token.ThrowIfCancellationRequested();
        var rest = data.AsSpan(_offset);
        int hashSize = format.ByteLength();
        int space = rest.IndexOf((byte)' ');
        int nul = rest.IndexOf((byte)0);
        if (space <= 0 || nul <= space + 1 || rest.Length - nul - 1 < hashSize)
            throw new InvalidDataException("Malformed Git tree entry.");
        GitFileMode mode = Mode(rest[..space]);
        var name = GitPath.EntryName(data.AsMemory(_offset + space + 1, nul - space - 1));
        var hash = rest.Slice(nul + 1, hashSize);
        if (!hash.ContainsAnyExcept((byte)0))
            throw new InvalidDataException("Null object ID in Git tree.");
        var entry = new GitTreeEntry(name, mode, new ObjectId(hash));
        if (_previous is { } previous)
        {
            if (previous.CompareName(entry) >= 0 || previous.Path == name ||
                (mode == GitFileMode.Directory && _possibleConflicts?.Contains(name) == true))
                throw new InvalidDataException("Duplicate or unordered Git tree entry.");

            // Files and directories of the same name can be separated by entries
            // such as "a.txt" between "a" and "a/". Only those prefixes need tracking.
            int length = previous.Path.Bytes.Length;
            if (previous.Mode != GitFileMode.Directory && name.Bytes.Length > length &&
                name.Bytes[length] < '/' && name.Bytes.StartsWith(previous.Path.Bytes))
                (_possibleConflicts ??= []).Add(previous.Path);
        }
        _previous = entry;
        _offset += nul + 1 + hashSize;
        return entry;
    }

    private static GitFileMode Mode(ReadOnlySpan<byte> mode)
    {
        if (mode.SequenceEqual("40000"u8)) return GitFileMode.Directory;
        if (mode.SequenceEqual("100644"u8)) return GitFileMode.Regular;
        if (mode.SequenceEqual("100755"u8)) return GitFileMode.Executable;
        if (mode.SequenceEqual("120000"u8)) return GitFileMode.SymbolicLink;
        if (mode.SequenceEqual("160000"u8)) return GitFileMode.GitLink;
        throw new InvalidDataException("Invalid Git file mode.");
    }
}
