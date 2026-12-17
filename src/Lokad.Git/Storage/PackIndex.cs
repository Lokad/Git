using System.Buffers;
using System.Buffers.Binary;
using System.Security.Cryptography;
using Microsoft.Win32.SafeHandles;

namespace Lokad.Git;

// One immutable v2 index. Keep names in Git's search order and build the reverse
// mapping once for OFS_DELTA and for the exact compressed extent of each entry.
internal sealed class PackIndex
{
    private const int NamesStart = 8 + 256 * 4;
    private readonly byte[] _data;
    private readonly byte[] _positions;
    private readonly int _hashSize;
    private readonly int _count;
    private readonly long _last;
    private readonly ushort[]? _slots;
    private readonly long[] _offsets = [];
    private readonly int[] _ordinals = [];

    internal long Size => _data.Length + _positions.Length + 12L * _ordinals.Length + 2L * (_slots?.Length ?? 0);
    internal DateTime LastWriteTimeUtc { get; }
    internal int IndexLength { get; }

    internal PackIndex(SafeFileHandle file, GitObjectFormat format, long byteLimit, CancellationToken token)
    {
        LastWriteTimeUtc = File.GetLastWriteTimeUtc(file);
        _hashSize = format.ByteLength();
        Span<byte> header = stackalloc byte[NamesStart];
        PackReader.ReadAt(file, header, 0);
        if (BinaryPrimitives.ReadUInt32BigEndian(header) != 0xff744f63 || BinaryPrimitives.ReadUInt32BigEndian(header[4..]) != 2)
            throw new InvalidDataException("Expected a version 2 pack index.");

        long count = BinaryPrimitives.ReadUInt32BigEndian(header[^4..]);
        long length = RandomAccess.GetLength(file);
        long largeBytes = length - NamesStart - count * (_hashSize + 8) - 2 * _hashSize;
        if (largeBytes < 0 || largeBytes % 8 != 0 || largeBytes / 8 > count)
            throw new InvalidDataException("Invalid pack index size.");
        if (length + count * 12 > byteLimit)
            throw new NotSupportedException("The pack index exceeds the repository index cache limit.");

        // Keep names and position data in separate arrays so a modest
        // index need not require one contiguous large object allocation.
        IndexLength = (int)length;
        _count = (int)count;
        _data = GC.AllocateUninitializedArray<byte>(NamesStart + _count * _hashSize);
        _positions = GC.AllocateUninitializedArray<byte>(IndexLength - _data.Length);
        header.CopyTo(_data);
        using var checksum = IncrementalHash.CreateHash(format.HashAlgorithm());
        checksum.AppendData(header);
        ReadTable(file, NamesStart, _data.AsSpan(NamesStart), checksum, token);
        ReadTable(file, _data.Length, _positions, checksum, token, _hashSize);
        Span<byte> digest = stackalloc byte[32];
        if (!_positions.AsSpan(^_hashSize).SequenceEqual(digest[..checksum.GetHashAndReset(digest)]))
            throw new InvalidDataException("Invalid pack index checksum.");

        ValidateNames(token);
        // Map each 16-byte bucket to an ordinal in dense packs. Fall back
        // to sorted offsets if a collision, sparse pack or size limit makes
        // this representation unsuitable.
        if (count is >= 128 and <= ushort.MaxValue && largeBytes == 0 && length + 16 * count <= byteLimit &&
            TryBuildSlots(out _last) is { } slots)
        {
            _slots = slots;
            return;
        }

        _offsets = new long[count];
        _ordinals = new int[count];
        for (int i = 0; i < count; i++)
        {
            _offsets[i] = Offset(i);
            _ordinals[i] = i;
        }
        Array.Sort(_offsets, _ordinals);
        token.ThrowIfCancellationRequested();
        for (int i = 0; i < count; i++)
            if (i == 0 ? _offsets[i] != 12 : _offsets[i] == _offsets[i - 1])
                throw new InvalidDataException("Invalid object offsets in pack index.");
        _last = count == 0 ? 0 : _offsets[^1];
    }

    private ushort[]? TryBuildSlots(out long last)
    {
        last = 0;
        var slots = new ushort[_count * 8];
        var positions = _positions.AsSpan(_count * 4, _count * 4);
        for (int i = 0; i < _count; i++)
        {
            uint offset = BinaryPrimitives.ReadUInt32BigEndian(positions[(4 * i)..]);
            uint slot = offset >> 4;
            if (slot >= slots.Length || slots[slot] != 0) return null;
            slots[slot] = (ushort)(i + 1);
            last = Math.Max(last, offset);
        }
        if (slots[0] == 0 || Offset(slots[0] - 1) != 12)
            throw new InvalidDataException("Invalid initial pack offset.");
        return slots;
    }

    private void ValidateNames(CancellationToken token)
    {
        ulong previous = 0;
        int ordinal = 0;
        for (int prefix = 0; prefix < 256; prefix++)
        {
            int end = Fanout(prefix);
            if (end < ordinal || end > _count)
                throw new InvalidDataException("Invalid pack fan-out table.");
            for (; ordinal < end; ordinal++)
            {
                if ((ordinal & 4095) == 0) token.ThrowIfCancellationRequested();
                ulong key = BinaryPrimitives.ReadUInt64BigEndian(_data.AsSpan(NamesStart + ordinal * _hashSize));
                if (key >> 56 != (uint)prefix || key < previous ||
                    (key == previous && ordinal != 0 && Name(ordinal - 1).SequenceCompareTo(Name(ordinal)) >= 0))
                    throw new InvalidDataException("Invalid object name table in pack index.");
                previous = key;
            }
        }
    }

    private static void ReadTable(SafeFileHandle file, int offset, Span<byte> bytes, IncrementalHash hash,
        CancellationToken token, int trailer = 0)
    {
        while (bytes.Length > 65536)
        {
            token.ThrowIfCancellationRequested();
            PackReader.ReadAt(file, bytes[..32768], offset);
            hash.AppendData(bytes[..32768]);
            offset += 32768;
            bytes = bytes[32768..];
        }
        token.ThrowIfCancellationRequested();
        PackReader.ReadAt(file, bytes, offset);
        hash.AppendData(bytes[..^trailer]);
    }

    private int Fanout(int prefix) => BinaryPrimitives.ReadInt32BigEndian(_data.AsSpan(8 + 4 * prefix));
    private ReadOnlySpan<byte> Name(int ordinal) => _data.AsSpan(NamesStart + ordinal * _hashSize, _hashSize);

    internal int Count => _count;

    internal long Offset(int ordinal)
    {
        uint value = BinaryPrimitives.ReadUInt32BigEndian(_positions.AsSpan(4 * (_count + ordinal)));
        if (value < 0x80000000) return value;
        long largePosition = _count * 8 + (value & 0x7fffffff) * 8L;
        if (largePosition > _positions.Length - 2 * _hashSize - 8)
            throw new InvalidDataException("Invalid large-offset reference in pack index.");
        return BinaryPrimitives.ReadInt64BigEndian(_positions.AsSpan((int)largePosition));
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
        int ordinal = FindOrdinal(id);
        return ordinal >= 0 ? Offset(ordinal) : -1;
    }

    // Repeated lookups in the primary pack of one ancestry walk. Delay
    // the linear scan until the walk is long enough to amortize it.
    internal sealed class AncestryLookup : IDisposable
    {
        private int _reads;
        private ushort[]? _hints;

        internal int Find(PackIndex index, ObjectId id)
        {
            if (_hints == null && index.Count is >= 2048 and <= ushort.MaxValue && ++_reads == 512)
            {
                _hints = ArrayPool<ushort>.Shared.Rent(1 << 16);
                for (int i = 0; i < index.Count; i++)
                    _hints[BinaryPrimitives.ReadUInt16BigEndian(index.Name(i))] = (ushort)i;
            }
            if (_hints != null)
            {
                // Prefix collisions and untouched slots in the rented array
                // are harmless. Only an exact full ID can skip the search.
                int n = _hints[id.LeadingWord >> 48];
                if (n < index.Count && new ObjectId(index.Name(n)) == id) return n;
            }
            return index.FindOrdinal(id);
        }

        public void Dispose()
        {
            if (_hints != null) ArrayPool<ushort>.Shared.Return(_hints);
            _hints = null;
        }
    }

    internal int FindOrdinal(ObjectId id)
    {
        // The fan-out narrows the search by the first byte. Compare the
        // leading word in Git order, then resolve ties with the full ID.
        ulong key = id.LeadingWord;
        int prefix = (int)(key >> 56);
        int start = prefix == 0 ? 0 : Fanout(prefix - 1);
        int end = Fanout(prefix);
        while (start < end)
        {
            int mid = (start + end) / 2;
            var bytes = Name(mid);
            ulong word = BinaryPrimitives.ReadUInt64BigEndian(bytes);
            if (word < key) start = mid + 1;
            else if (word > key) end = mid;
            else
            {
                var name = new ObjectId(bytes);
                int order = name.CompareDigest(id);
                if (order == 0) return name == id ? mid : -1;
                if (order < 0) start = mid + 1;
                else end = mid;
            }
        }
        return -1;
    }

    internal IEnumerable<ObjectId> Find(string prefix, CancellationToken token)
    {
        var target = Convert.FromHexString(prefix.PadRight(_hashSize * 2, '0'));
        for (int i = LowerBound(target); i < _count; i++)
        {
            token.ThrowIfCancellationRequested();
            var id = new ObjectId(Name(i));
            if (prefix.Length != 0 && !id.ToString().StartsWith(prefix, StringComparison.Ordinal)) break;
            yield return id;
        }
    }

    internal (ObjectId Id, long End) GetEntry(long start, long packLength)
    {
        if (_slots is { } slots)
        {
            long bucket = start >> 4;
            if ((ulong)bucket >= (uint)slots.Length)
                throw new InvalidDataException("Delta base is not an indexed object.");
            int ordinal = slots[bucket] - 1;
            if (ordinal < 0 || Offset(ordinal) != start)
                throw new InvalidDataException("Delta base is not an indexed object.");
            var rest = slots.AsSpan((int)bucket + 1);
            int next = rest.IndexOfAnyExcept((ushort)0);
            return (new ObjectId(Name(ordinal)), next < 0 ? packLength - _hashSize : Offset(rest[next] - 1));
        }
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
            BinaryPrimitives.ReadUInt32BigEndian(header[8..]) != _count ||
            (_count == 0 ? end != 12 : end <= _last))
            throw new InvalidDataException("Pack header or length disagrees with index.");

        Span<byte> trailer = stackalloc byte[_hashSize];
        pack.Position = end;
        pack.ReadExactly(trailer);
        if (!trailer.SequenceEqual(_positions.AsSpan(_positions.Length - 2 * _hashSize, _hashSize)))
            throw new InvalidDataException("Pack checksum disagrees with index.");
    }
}
