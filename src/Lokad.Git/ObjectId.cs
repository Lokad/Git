using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Lokad.Git;

/// <summary>The hash used for all object names in a repository.</summary>
public enum GitObjectFormat
{
    /// <summary>20-byte object names.</summary>
    Sha1 = 1,
    /// <summary>32-byte object names.</summary>
    Sha256
}

internal static class ObjectFormatExtensions
{
    internal static int ByteLength(this GitObjectFormat format) => format switch
    {
        GitObjectFormat.Sha1 => 20,
        GitObjectFormat.Sha256 => 32,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    internal static HashAlgorithmName HashAlgorithm(this GitObjectFormat format) => format switch
    {
        GitObjectFormat.Sha1 => HashAlgorithmName.SHA1,
        GitObjectFormat.Sha256 => HashAlgorithmName.SHA256,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };
}

/// <summary>A complete SHA-1 or SHA-256 object name. The default value is invalid.</summary>
public readonly struct ObjectId : IEquatable<ObjectId>
{
    private readonly ulong _a, _b, _c, _d;

    /// <summary>The algorithm implied by this ID's length.</summary>
    public GitObjectFormat Format { get; }

    /// <summary>Copies a complete binary object name in Git byte order.</summary>
    public ObjectId(ReadOnlySpan<byte> bytes)
    {
        Format = bytes.Length switch
        {
            20 => GitObjectFormat.Sha1,
            32 => GitObjectFormat.Sha256,
            _ => throw new ArgumentException("Expected 20 or 32 bytes.", nameof(bytes))
        };
        _a = BinaryPrimitives.ReadUInt64BigEndian(bytes);
        _b = BinaryPrimitives.ReadUInt64BigEndian(bytes[8..]);
        if (Format == GitObjectFormat.Sha1)
            _c = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        else
        {
            _c = BinaryPrimitives.ReadUInt64BigEndian(bytes[16..]);
            _d = BinaryPrimitives.ReadUInt64BigEndian(bytes[24..]);
        }
    }

    /// <summary>Writes the binary object name in Git byte order.</summary>
    public void CopyTo(Span<byte> destination)
    {
        if (destination.Length < Format.ByteLength())
            throw new ArgumentException("Insufficient space for object ID.", nameof(destination));
        BinaryPrimitives.WriteUInt64BigEndian(destination, _a);
        BinaryPrimitives.WriteUInt64BigEndian(destination[8..], _b);
        if (Format == GitObjectFormat.Sha1)
            BinaryPrimitives.WriteUInt32BigEndian(destination[16..], (uint)_c);
        else
        {
            BinaryPrimitives.WriteUInt64BigEndian(destination[16..], _c);
            BinaryPrimitives.WriteUInt64BigEndian(destination[24..], _d);
        }
    }

    /// <summary>Parses a full 40 or 64 digit hexadecimal object name.</summary>
    public static ObjectId Parse(string text) => TryParse(text, out var id)
        ? id : throw new FormatException("Expected a complete hexadecimal Git object ID.");

    /// <summary>Parses a full hexadecimal object name, accepting either case.</summary>
    public static bool TryParse(ReadOnlySpan<char> text, out ObjectId id)
    {
        Span<byte> bytes = stackalloc byte[32];
        if (text.Length is 40 or 64 &&
            Convert.FromHexString(text, bytes, out _, out int written) == OperationStatus.Done)
        {
            id = new ObjectId(bytes[..written]);
            return true;
        }

        id = default;
        return false;
    }

    private static readonly SearchValues<byte> HexDigits = SearchValues.Create("0123456789abcdefABCDEF"u8);

    internal static void ValidateHeader(ReadOnlySpan<byte> text, GitObjectFormat format)
    {
        if (text.Length != format.ByteLength() * 2 || text.ContainsAnyExcept(HexDigits) ||
            !text.ContainsAnyExcept((byte)'0'))
            throw new InvalidDataException("Invalid object ID in Git header.");
    }

    internal static ObjectId FromHeader(ReadOnlySpan<byte> text, GitObjectFormat format)
    {
        Span<byte> bytes = stackalloc byte[32];
        if (text.Length != format.ByteLength() * 2 ||
            Convert.FromHexString(text, bytes, out _, out int written) != OperationStatus.Done ||
            !bytes[..written].ContainsAnyExcept((byte)0))
            throw new InvalidDataException("Invalid object ID in Git header.");
        return new ObjectId(bytes[..written]);
    }

    /// <summary>The full lowercase hexadecimal name.</summary>
    public override string ToString()
    {
        if (Format == 0) return string.Empty;
        Span<byte> bytes = stackalloc byte[Format.ByteLength()];
        CopyTo(bytes);
        return Convert.ToHexStringLower(bytes);
    }

    /// <inheritdoc />
    public bool Equals(ObjectId other) => Format == other.Format &&
        _a == other._a && _b == other._b && _c == other._c && _d == other._d;

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ObjectId id && Equals(id);

    /// <inheritdoc />
    public override int GetHashCode() => HashCode.Combine(Format, _a, _b, _c, _d);

    // Pack index order within a single object format.
    internal ulong LeadingWord => _a;

    // SHA-1 produces five words in Git digest order.
    internal void GetSha1Words(out uint a, out uint b, out uint c, out uint d, out uint e)
    {
        a = (uint)(_a >> 32);
        b = (uint)_a;
        c = (uint)(_b >> 32);
        d = (uint)_b;
        e = (uint)_c;
    }

    internal int CompareDigest(ObjectId other)
    {
        int order = _a.CompareTo(other._a);
        if (order == 0) order = _b.CompareTo(other._b);
        if (order == 0) order = _c.CompareTo(other._c);
        return order == 0 ? _d.CompareTo(other._d) : order;
    }

    // Verified objects already have uniformly distributed digests. The cache
    // needs just a bucket number here and still checks the full ID on a hit.
    internal sealed class DigestComparer : IEqualityComparer<ObjectId>
    {
        internal static readonly DigestComparer Instance = new();
        public bool Equals(ObjectId x, ObjectId y) => x == y;
        public int GetHashCode(ObjectId id) => (int)(id._a ^ id._c);
    }

    /// <summary>Compares both algorithm and bytes.</summary>
    public static bool operator ==(ObjectId left, ObjectId right) => left.Equals(right);

    /// <summary>Compares both algorithm and bytes.</summary>
    public static bool operator !=(ObjectId left, ObjectId right) => !left.Equals(right);
}

/// <summary>A branch, tag or abbreviated object name has multiple matches.</summary>
public sealed class AmbiguousRevisionException(string revision)
    : Exception($"Ambiguous revision '{revision}'.");
