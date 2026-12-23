using System.Buffers;
using System.Buffers.Binary;
using System.IO.Compression;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Lokad.Git;

internal sealed partial class PackStore
{
    // Short ranges usually touch a tiny fraction of a cold index. Keep
    // both handles local to this cursor and never cache a partial index.
    // A miss, a pack switch or an unsupported entry resumes normal lookup.
    private Probe? TryProbe(ObjectId id, CancellationToken token)
    {
        if (id.Format != format) return null;
        int width = format.ByteLength();
        var header = new byte[PackIndex.NamesStart];
        Span<byte> expected = stackalloc byte[width];
        try
        {
            // Bound the extra work before a complete directory search.
            int remaining = 4;
            foreach (var path in Directory.EnumerateFiles(_directory, "pack-*.idx"))
            {
                token.ThrowIfCancellationRequested();
                if (remaining-- == 0 || _indexes.Find(path) != null) break;
                var index = TryOpen(path);
                if (index is null) continue;
                SafeFileHandle? pack = null;
                PackReader? reader = null;
                try
                {
                    int count = Probe.ReadHeader(index, header, width);
                    if (count < 0) break;
                    int ordinal = Probe.Find(index, header, width, id);
                    if (ordinal < 0) continue;
                    pack = TryOpen(Path.ChangeExtension(path, ".pack"));
                    if (pack is null) break;
                    index.ReadExactly(expected, PackIndex.NamesStart + count * (width + 8));
                    reader = new PackReader(pack, RandomAccess.GetLength(pack));
                    PackIndex.ValidatePack(reader, count, 12, expected);
                    var probe = new Probe(index, pack, reader, header, width, count, ordinal);
                    index = pack = null; // Ownership passes to the cursor.
                    reader = null;
                    return probe;
                }
                finally
                {
                    reader?.Dispose();
                    index?.Dispose();
                    pack?.Dispose();
                }
            }
        }
        catch (DirectoryNotFoundException) { }
        catch (EndOfStreamException) { }
        return null;
    }

    private sealed class Probe(SafeFileHandle index, SafeFileHandle file, PackReader pack,
        byte[] header, int width, int count, int firstOrdinal) : IDisposable
    {
        internal static int ReadHeader(SafeFileHandle index, byte[] header, int width)
        {
            index.ReadExactly(header, 0);
            PackIndex.ValidateHeader(header);
            int count = 0;
            for (int i = 0; i < 256; i++)
            {
                int next = Fanout(header, i);
                if (next < count) return -1;
                count = next;
            }
            // Leave large offsets to the full reader.
            long length = RandomAccess.GetLength(index);
            return length == PackIndex.NamesStart + (long)count * (width + 8) + 2 * width &&
                length + 12L * count <= CacheLimit ? count : -1;
        }

        private static int Fanout(byte[] header, int prefix) =>
            BinaryPrimitives.ReadInt32BigEndian(header.AsSpan(8 + 4 * prefix));

        // Predict a window from the next three bytes of the ID. Search
        // remaining windows by bisection. Only a full ID match counts.
        internal static int Find(SafeFileHandle index, byte[] header, int width, ObjectId id,
            byte[]? names = null)
        {
            ulong key = id.LeadingWord;
            int prefix = (int)(key >> 56);
            int low = prefix == 0 ? 0 : Fanout(header, prefix - 1);
            int high = Fanout(header, prefix);
            Span<byte> buffer = stackalloc byte[1024];
            int capacity = buffer.Length / width;
            int guess = low + (int)(((long)(high - low) * (int)((key >> 32) & 0xffffff)) >> 24);
            while (low < high)
            {
                int start = low, end = high;
                if (names is null)
                {
                    start = Math.Max(low, Math.Min(high - capacity, guess - capacity / 2));
                    end = Math.Min(high, start + capacity);
                    index.ReadExactly(buffer[..((end - start) * width)], PackIndex.NamesStart + start * width);
                }
                int a = start, b = end;
                while (a < b)
                {
                    int mid = (a + b) / 2;
                    var name = names is null ? buffer.Slice((mid - start) * width, width)
                        : names.AsSpan(mid * width, width);
                    int order = BinaryPrimitives.ReadUInt64BigEndian(name).CompareTo(key);
                    if (order == 0) order = new ObjectId(name).CompareDigest(id);
                    if (order < 0) a = mid + 1;
                    else if (order > 0) b = mid;
                    else return mid;
                }
                if (a == start) high = start;
                else if (a == end) low = end;
                else return -1;
                guess = low + (high - low) / 2;
            }
            return -1;
        }

        // One pooled read avoids two seeks per commit between the CRC
        // and offset columns. Include names if they fit in 1 MiB. For
        // larger indexes, probe each column directly instead.
        private readonly int _nameBytes = count * width <= 1 << 20 ? count * width : 0;
        private byte[]? _columns;

        private uint ReadNumber(int position)
        {
            if (_columns != null)
                return BinaryPrimitives.ReadUInt32BigEndian(_columns.AsSpan(_nameBytes + position));
            Span<byte> bytes = stackalloc byte[4];
            index.ReadExactly(bytes, PackIndex.NamesStart + count * width + position);
            return BinaryPrimitives.ReadUInt32BigEndian(bytes);
        }

        // OFS_DELTA stores a distance instead of a name. Verify the
        // base against the ID at the corresponding offset table slot.
        // Cap cumulative scans per cursor at 64 MiB. Delta-heavy walks
        // then switch to the general reader's reverse index.
        private int _remainingOffsets = (64 << 20) / sizeof(int);
        private byte[]? _offsets;

        private int BaseOrdinal(int offset)
        {
            if (count > _remainingOffsets) return -1;
            _remainingOffsets -= count;
            if (_columns is null && _offsets is null)
            {
                _offsets = ArrayPool<byte>.Shared.Rent(4 * count);
                index.ReadExactly(_offsets.AsSpan(0, 4 * count), PackIndex.NamesStart + count * (width + 4));
            }
            var offsets = _columns is null ? _offsets.AsSpan(0, 4 * count)
                : _columns.AsSpan(_nameBytes + 4 * count, 4 * count);
            return MemoryMarshal.Cast<byte, int>(offsets).IndexOf(
                BitConverter.IsLittleEndian ? BinaryPrimitives.ReverseEndianness(offset) : offset);
        }

        internal GitObject? TryRead(ObjectId id, Cursor cursor, CancellationToken token)
        {
            try
            {
                token.ThrowIfCancellationRequested();
                int ordinal = firstOrdinal;
                if (ordinal >= 0)
                {
                    firstOrdinal = -1;
                    int size = _nameBytes + 8 * count;
                    if (size <= 4 << 20)
                    {
                        _columns = ArrayPool<byte>.Shared.Rent(size);
                        index.ReadExactly(_columns.AsSpan(0, size), PackIndex.NamesStart + count * width - _nameBytes);
                    }
                }
                else ordinal = Find(index, header, width, id, _nameBytes == 0 ? null : _columns);
                return ordinal < 0 ? null : Read(id, ordinal, cursor, token, 0, out _);
            }
            catch (EndOfStreamException) { return null; }
        }

        private GitObject? Read(ObjectId id, int ordinal, Cursor cursor, CancellationToken token,
            int pending, out int depth)
        {
            token.ThrowIfCancellationRequested();
            depth = 0;
            // Bound recursion and reverse searches. The general reader
            // handles deeper chains iteratively and checks the full depth.
            if (pending > 32) return null;
            if (pending != 0 && cursor.FindBase(id, pending, out depth) is { } saved) return saved;
            int crc = 4 * ordinal;
            uint offset = ReadNumber(crc + 4 * count);
            long available = pack.Length - width - offset;
            if (offset is < 12 or > int.MaxValue || available < 10) return null;
            // Allow for the size header and either form of delta base.
            pack.SeekCommit(offset, offset + Math.Min(available, 1024 + 10 + width));
            int first = ReadByte(pack);
            int kind = (first >> 4) & 7;
            if (kind is not (1 or 6 or 7)) return null;
            long length = ReadLength(pack, first);
            if (length > GitObject.BufferedLimit) return null;
            long distance = kind == 6 ? ReadDistance(pack) : 0;
            Span<byte> name = stackalloc byte[width];
            if (kind == 7) pack.ReadExactly(name);
            int bytes = (int)(pack.Position - offset);
            if (available <= bytes) return null;
            pack.Position = offset;
            var entry = pack.Peek((int)Math.Min(available, 1024 + bytes));
            var payload = new byte[(int)length];
            // The input can contain more entries. Verify the compressed
            // extent (including the header) before checking the object hash.
            if (!SmallInflater.TryDecodePrefix(entry[bytes..], payload, out int used))
            {
                // A valid DEFLATE block can exceed the small decoder's table
                // widths. Stay inside the buffered prefix and avoid read-ahead
                // into the next entry. A longer member resumes normal lookup.
                pack.Position = offset + bytes;
                using var input = new ZlibMemberInput(pack, offset + entry.Length, limit: 1);
                using var inflater = new ZLibStream(input, CompressionMode.Decompress);
                inflater.ReadExactly(payload);
                if (inflater.ReadByte() != -1) return null;
                used = (int)(pack.Position - offset) - bytes;
            }
            if (Crc32.Append(0, entry[..(bytes + used)]) != ReadNumber(crc)) return null;
            if (kind == 1) return GitObject.VerifyBuffer(id, GitObjectKind.Commit, payload);

            int basisOrdinal;
            if (kind == 6)
            {
                if (distance <= 0 || distance > offset - 12) return null;
                basisOrdinal = BaseOrdinal((int)(offset - distance));
                if (basisOrdinal < 0) return null;
                if (_nameBytes == 0) index.ReadExactly(name, PackIndex.NamesStart + width * basisOrdinal);
                else _columns.AsSpan(width * basisOrdinal, width).CopyTo(name);
            }
            else
            {
                basisOrdinal = Find(index, header, width, new ObjectId(name), _nameBytes == 0 ? null : _columns);
                if (basisOrdinal < 0) return null;
            }
            using var basis = Read(new ObjectId(name), basisOrdinal, cursor, token, pending + 1, out depth);
            if (basis is null) return null;
            cursor.RememberBase(basis, depth++);
            using var instructions = new MemoryStream(payload, writable: false);
            using var delta = new PackDeltaStream(basis.Content, instructions, length, token);
            return delta.Length <= GitObject.BufferedLimit
                ? GitObject.ReadVerified(id, GitObjectKind.Commit, delta.Length, delta, token)
                : null;
        }

        public void Dispose()
        {
            if (_columns is not null) ArrayPool<byte>.Shared.Return(_columns);
            if (_offsets is not null) ArrayPool<byte>.Shared.Return(_offsets);
            pack.Dispose();
            file.Dispose();
            index.Dispose();
        }
    }
}
