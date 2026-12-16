using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Lokad.NGit;

// One immutable v2 index. Keep names in Git's search order and build the reverse
// mapping once for OFS_DELTA and for the exact compressed extent of each entry.
internal sealed class PackIndex
{
    private const int NamesStart = 8 + 256 * 4;
    private readonly byte[] _data;
    private readonly int _hashSize;
    private readonly int _offsetsStart;
    private readonly long[] _offsets;
    private readonly int[] _ordinals;

    internal long Size => _data.Length + 12L * _ordinals.Length;
    internal DateTime LastWriteTimeUtc { get; }
    internal int IndexLength => _data.Length;

    internal PackIndex(FileStream file, GitObjectFormat format, long byteLimit, CancellationToken token)
    {
        LastWriteTimeUtc = File.GetLastWriteTimeUtc(file.SafeFileHandle);
        _hashSize = format.ByteLength();
        Span<byte> header = stackalloc byte[NamesStart];
        file.ReadExactly(header);
        if (BinaryPrimitives.ReadUInt32BigEndian(header) != 0xff744f63 || BinaryPrimitives.ReadUInt32BigEndian(header[4..]) != 2)
            throw new InvalidDataException("Expected a version 2 pack index.");

        long count = BinaryPrimitives.ReadUInt32BigEndian(header[^4..]);
        long length = file.Length;
        long largeBytes = length - NamesStart - count * (_hashSize + 8) - 2 * _hashSize;
        if (largeBytes < 0 || largeBytes % 8 != 0 || largeBytes / 8 > count)
            throw new InvalidDataException("Invalid pack index size.");
        if (length + count * 12 > byteLimit)
            throw new NotSupportedException("The pack index exceeds the repository index cache limit.");

        _data = GC.AllocateUninitializedArray<byte>((int)length);
        header.CopyTo(_data);
        using var checksum = IncrementalHash.CreateHash(format.HashAlgorithm());
        checksum.AppendData(header);
        for (int i = NamesStart; i < _data.Length - _hashSize;)
        {
            token.ThrowIfCancellationRequested();
            var chunk = _data.AsSpan(i, Math.Min(_data.Length - _hashSize - i, 65536));
            file.ReadExactly(chunk);
            checksum.AppendData(chunk);
            i += chunk.Length;
        }
        file.ReadExactly(_data.AsSpan(^_hashSize));
        if (!_data.AsSpan(^_hashSize).SequenceEqual(checksum.GetHashAndReset()))
            throw new InvalidDataException("Invalid pack index checksum.");

        _offsetsStart = NamesStart + (int)count * (_hashSize + 4);
        _offsets = new long[count];
        _ordinals = new int[count];
        int ordinal = 0;
        for (int prefix = 0; prefix < 256; prefix++)
        {
            int end = Fanout(prefix);
            if (end < ordinal || end > count)
                throw new InvalidDataException("Invalid pack fan-out table.");
            for (; ordinal < end; ordinal++)
            {
                if ((ordinal & 4095) == 0) token.ThrowIfCancellationRequested();
                if (Name(ordinal)[0] != prefix ||
                    (ordinal > 0 && Name(ordinal - 1).SequenceCompareTo(Name(ordinal)) >= 0))
                    throw new InvalidDataException("Invalid object name table in pack index.");
                _offsets[ordinal] = Offset(ordinal);
                _ordinals[ordinal] = ordinal;
            }
        }

        Array.Sort(_offsets, _ordinals);
        token.ThrowIfCancellationRequested();
        for (int i = 0; i < count; i++)
            if (i == 0 ? _offsets[i] != 12 : _offsets[i] == _offsets[i - 1])
                throw new InvalidDataException("Invalid object offsets in pack index.");
    }

    private int Fanout(int prefix) => BinaryPrimitives.ReadInt32BigEndian(_data.AsSpan(8 + 4 * prefix));
    private ReadOnlySpan<byte> Name(int ordinal) => _data.AsSpan(NamesStart + ordinal * _hashSize, _hashSize);

    private long Offset(int ordinal)
    {
        uint value = BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(_offsetsStart + 4 * ordinal));
        if (value < 0x80000000) return value;
        long largePosition = _offsetsStart + _ordinals.Length * 4 + (value & 0x7fffffff) * 8L;
        if (largePosition > _data.Length - 2 * _hashSize - 8)
            throw new InvalidDataException("Invalid large-offset reference in pack index.");
        return BinaryPrimitives.ReadInt64BigEndian(_data.AsSpan((int)largePosition));
    }

    private int LowerBound(ReadOnlySpan<byte> target)
    {
        int start = target[0] == 0 ? 0 : Fanout(target[0] - 1);
        int end = Fanout(target[0]);
        while (start < end)
        {
            int mid = (start + end) / 2;
            if (Name(mid).SequenceCompareTo(target) < 0) start = mid + 1;
            else end = mid;
        }
        return start;
    }

    internal long FindOffset(ObjectId id)
    {
        Span<byte> bytes = stackalloc byte[_hashSize];
        id.CopyTo(bytes);
        int ordinal = LowerBound(bytes);
        return ordinal < _ordinals.Length && Name(ordinal).SequenceEqual(bytes) ? Offset(ordinal) : -1;
    }

    internal IEnumerable<ObjectId> Find(string prefix, CancellationToken token)
    {
        var target = Convert.FromHexString(prefix.PadRight(_hashSize * 2, '0'));
        for (int i = LowerBound(target); i < _ordinals.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var id = new ObjectId(Name(i));
            if (!id.ToString().StartsWith(prefix, StringComparison.Ordinal)) break;
            yield return id;
        }
    }

    internal (ObjectId Id, long End) GetEntry(long start, long packLength)
    {
        int index = Array.BinarySearch(_offsets, start);
        if (index < 0) throw new InvalidDataException("Delta base is not an indexed object.");
        long end = index + 1 < _offsets.Length ? _offsets[index + 1] : packLength - _hashSize;
        return (new ObjectId(Name(_ordinals[index])), end);
    }

    // Only keep small packs as snapshots if their full contents match the
    // validated index. Objects in the snapshot still require individual hashes.
    internal bool Matches(ReadOnlySpan<byte> pack)
    {
        Span<byte> digest = stackalloc byte[32];
        if (_hashSize == 20) SHA1.HashData(pack[..^20], digest);
        else SHA256.HashData(pack[..^32], digest);
        return digest[.._hashSize].SequenceEqual(pack[^_hashSize..]);
    }

    internal void ValidatePack(Stream pack)
    {
        Span<byte> header = stackalloc byte[12];
        pack.ReadExactly(header);
        long end = pack.Length - _hashSize;
        if (!header[..4].SequenceEqual("PACK"u8) ||
            BinaryPrimitives.ReadUInt32BigEndian(header[4..]) is not (2 or 3) ||
            BinaryPrimitives.ReadUInt32BigEndian(header[8..]) != _ordinals.Length ||
            (_offsets.Length == 0 ? end != 12 : end <= _offsets[^1]))
            throw new InvalidDataException("Pack header or length disagrees with index.");

        Span<byte> trailer = stackalloc byte[_hashSize];
        pack.Position = end;
        pack.ReadExactly(trailer);
        if (!trailer.SequenceEqual(_data.AsSpan(_data.Length - 2 * _hashSize, _hashSize)))
            throw new InvalidDataException("Pack checksum disagrees with index.");
    }
}
