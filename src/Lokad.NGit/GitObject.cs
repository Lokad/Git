using System.Buffers;
using System.Security.Cryptography;

namespace Lokad.NGit;

/// <summary>The four canonical Git object types, after resolving any deltas.</summary>
public enum GitObjectKind
{
    /// <summary>A snapshot with its history and metadata.</summary>
    Commit = 1,
    /// <summary>A directory.</summary>
    Tree,
    /// <summary>File or symbolic link content.</summary>
    Blob,
    /// <summary>An annotated tag.</summary>
    Tag
}

/// <summary>A verified snapshot. Dispose it to release its stream and any temporary file.</summary>
public sealed class GitObject : IDisposable
{
    /// <summary>The hash of the canonical header and content.</summary>
    public ObjectId Id { get; }

    /// <summary>The decoded object type.</summary>
    public GitObjectKind Kind { get; }

    /// <summary>Uncompressed length in bytes, excluding the header.</summary>
    public long Length { get; }

    /// <summary>A private, seekable stream positioned at the start of the payload on return.</summary>
    public Stream Content { get; }

    private GitObject(ObjectId id, GitObjectKind kind, Stream content)
    {
        Id = id;
        Kind = kind;
        Content = content;
        Length = content.Length;
    }

    /// <summary>Releases the content stream.</summary>
    public void Dispose() => Content.Dispose();

    internal static GitObjectKind ParseKind(ReadOnlySpan<byte> type)
    {
        if (type.SequenceEqual("commit"u8)) return GitObjectKind.Commit;
        if (type.SequenceEqual("tree"u8)) return GitObjectKind.Tree;
        if (type.SequenceEqual("blob"u8)) return GitObjectKind.Blob;
        if (type.SequenceEqual("tag"u8)) return GitObjectKind.Tag;
        throw new InvalidDataException("Unknown Git object type.");
    }

    private static int WriteHeader(Span<byte> header, GitObjectKind kind, long length)
    {
        ReadOnlySpan<byte> type = kind switch
        {
            GitObjectKind.Commit => "commit "u8,
            GitObjectKind.Tree => "tree "u8,
            GitObjectKind.Blob => "blob "u8,
            GitObjectKind.Tag => "tag "u8,
            _ => throw new InvalidDataException("Invalid Git object type.")
        };

        type.CopyTo(header);
        System.Buffers.Text.Utf8Formatter.TryFormat(length, header[type.Length..], out int written);
        header[type.Length + written] = 0;
        return type.Length + written + 1;
    }

    internal const int BufferedLimit = 8192;

    internal static GitObject VerifyBuffer(ObjectId id, GitObjectKind kind, byte[] bytes)
    {
        if (bytes.Length > BufferedLimit) throw new ArgumentOutOfRangeException(nameof(bytes));
        Span<byte> canonical = stackalloc byte[32 + bytes.Length];
        int header = WriteHeader(canonical, kind, bytes.Length);
        bytes.CopyTo(canonical[header..]);
        canonical = canonical[..(header + bytes.Length)];
        Span<byte> digest = stackalloc byte[32];
        int size = id.Format == GitObjectFormat.Sha1
            ? SHA1.HashData(canonical, digest) : SHA256.HashData(canonical, digest);
        if (id != new ObjectId(digest[..size]))
            throw new InvalidDataException("Git object hash mismatch.");
        return new GitObject(id, kind, new MemoryStream(bytes, 0, bytes.Length, writable: true, publiclyVisible: true));
    }

    internal static GitObject ReadVerified(ObjectId id, GitObjectKind kind, long length,
        Stream uncompressedContent, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (length < 0) throw new InvalidDataException("Negative object length.");
        using var hash = IncrementalHash.CreateHash(id.Format.HashAlgorithm());
        Span<byte> header = stackalloc byte[32];
        int size = WriteHeader(header, kind, length);
        hash.AppendData(header[..size]);

        Stream snapshot = Scratch.Create(length);
        try
        {
            CopyAndHash(uncompressedContent, snapshot, length, hash, cancellationToken);
            Span<byte> digest = stackalloc byte[32];
            if (id != new ObjectId(digest[..hash.GetHashAndReset(digest)]))
                throw new InvalidDataException("Git object hash mismatch.");
            snapshot.Position = 0;
            return new GitObject(id, kind, snapshot);
        }
        catch
        {
            snapshot.Dispose();
            throw;
        }
    }

    private static void CopyAndHash(Stream source, Stream destination, long remaining,
        IncrementalHash hash, CancellationToken cancellationToken)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent((int)Math.Min(remaining, 65536));
        try
        {
            while (remaining > 0)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int read = source.Read(buffer.AsSpan(0, (int)Math.Min(buffer.Length, remaining)));
                if (read == 0) throw new InvalidDataException("Git object shorter than declared.");
                hash.AppendData(buffer.AsSpan(0, read));
                destination.Write(buffer.AsSpan(0, read));
                remaining -= read;
            }
            if (source.ReadByte() != -1) throw new InvalidDataException("Git object longer than declared.");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }
}
