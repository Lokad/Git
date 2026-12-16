using System.Text;

namespace Lokad.NGit;

/// <summary>A relative, slash-separated path of exact Git tree bytes, independent of the host filesystem.</summary>
public readonly struct GitPath : IEquatable<GitPath>, IComparable<GitPath>
{
    private readonly ReadOnlyMemory<byte> _bytes;

    /// <summary>The raw bytes. These need not be valid UTF-8.</summary>
    public ReadOnlySpan<byte> Bytes => _bytes.Span;

    /// <summary>Encodes a relative Git path as UTF-8.</summary>
    public GitPath(string path) : this(new UTF8Encoding(false, true).GetBytes(path).AsMemory()) { }

    /// <summary>Copies the supplied path bytes.</summary>
    public GitPath(ReadOnlySpan<byte> path) : this(path.ToArray().AsMemory()) { }

    private GitPath(ReadOnlyMemory<byte> path)
    {
        foreach (var range in path.Span.Split((byte)'/'))
            if (!ValidName(path.Span[range]))
                throw new ArgumentException("Expected a relative Git path without empty, dot or dot-dot components.", nameof(path));
        _bytes = path;
    }

    private static bool ValidName(ReadOnlySpan<byte> name) => !name.IsEmpty &&
        !name.ContainsAny((byte)0, (byte)'/') && !name.SequenceEqual("."u8) && !name.SequenceEqual(".."u8);

    internal static GitPath EntryName(ReadOnlyMemory<byte> name) =>
        ValidName(name.Span) ? new GitPath(name) : throw new InvalidDataException("Invalid Git tree entry name.");

    internal GitPath Join(GitPath child)
    {
        if (Bytes.IsEmpty) return child;
        if ((long)Bytes.Length + 1 + child.Bytes.Length > 1024 * 1024)
            throw new NotSupportedException("Repository path exceeds 1 MiB.");
        byte[] path = [.. Bytes, (byte)'/', .. child.Bytes];
        return new GitPath(path.AsMemory());
    }

    /// <summary>Decodes the path as UTF-8, replacing invalid sequences for display.</summary>
    public override string ToString() => Encoding.UTF8.GetString(Bytes);
    /// <inheritdoc />
    public int CompareTo(GitPath other) => Bytes.SequenceCompareTo(other.Bytes);
    /// <inheritdoc />
    public bool Equals(GitPath other) => Bytes.SequenceEqual(other.Bytes);
    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is GitPath path && Equals(path);
    /// <inheritdoc />
    public override int GetHashCode()
    {
        var hash = new HashCode();
        hash.AddBytes(Bytes);
        return hash.ToHashCode();
    }
    /// <summary>Compares raw path bytes.</summary>
    public static bool operator ==(GitPath left, GitPath right) => left.Equals(right);
    /// <summary>Compares raw path bytes.</summary>
    public static bool operator !=(GitPath left, GitPath right) => !left.Equals(right);
}
