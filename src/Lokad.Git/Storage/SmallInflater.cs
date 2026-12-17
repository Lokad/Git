using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;

namespace Lokad.Git;

// Decode fixed blocks and small single dynamic blocks without allocating
// a stream per entry. Any unsupported encoding or failed check goes
// through the normal zlib reader from the beginning of the entry.
internal static partial class SmallInflater
{
    private static readonly ushort[] Symbols = CreateTable();
    private static ReadOnlySpan<ushort> Lengths =>
        [3, 4, 5, 6, 7, 8, 9, 10, 11, 13, 15, 17, 19, 23, 27, 31, 35, 43, 51, 59, 67, 83, 99, 115, 131, 163, 195, 227, 258];
    private static ReadOnlySpan<byte> DistanceCodes =>
        [0, 16, 8, 24, 4, 20, 12, 28, 2, 18, 10, 26, 6, 22, 14, 30, 1, 17, 9, 25, 5, 21, 13, 29, 3, 19, 11, 27, 7, 23, 15, 31];

    // RFC 1951 section 3.2.6. Index by the next nine bits in wire order.
    private static ushort[] CreateTable()
    {
        var table = new ushort[512];
        Add(0, 143, 8, 48);
        Add(144, 255, 9, 400);
        Add(256, 279, 7, 0);
        Add(280, 287, 8, 192);
        return table;

        void Add(int first, int last, int bits, int code)
        {
            for (int symbol = first; symbol <= last; symbol++, code++)
            {
                int reverse = 0;
                for (int i = 0; i < bits; i++)
                    reverse = (reverse << 1) | ((code >> i) & 1);
                for (int i = reverse; i < table.Length; i += 1 << bits)
                    table[i] = (ushort)((bits << 9) | symbol);
            }
        }
    }

    // Restrict dynamic tables to short streams where zlib setup is
    // expensive relative to decoding. TryDecode checks the actual trees.
    internal static bool CanDecode(ReadOnlySpan<byte> data) =>
        data.Length >= 8 && data[0] == 0x78 && (data[1] & 32) == 0 &&
        (0x7800 + data[1]) % 31 == 0 && ((data[2] & 6) == 2 ||
            (data.Length is >= 10 and <= 1024 && (data[2] & 7) == 5));

    internal static bool TryDecode(ReadOnlySpan<byte> data, Span<byte> output)
    {
        if (!CanDecode(data) || data.Length > 65536) return false;
        if ((data[2] & 7) == 5) return TryDynamic(data, output);
        bool final = (data[2] & 1) != 0;
        int bit = 19; // zlib header, BFINAL, BTYPE
        int end = (data.Length - 4) * 8;
        int written = 0;
        while (bit < end)
        {
            int code = Symbols[Peek(data, bit) & 511];
            bit += code >> 9;
            int symbol = code & 511;
            if (symbol < 256)
            {
                if (written == output.Length) return false;
                output[written++] = (byte)symbol;
                if (Ssse3.IsSupported && symbol < 144 && end - bit >= 120 && output.Length - written >= 16)
                {
                    int count = Avx2.IsSupported && end - bit >= 256 && output.Length - written >= 32
                        ? Literals32(data[(bit >> 3)..], bit & 7, output[written..])
                        : Literals(data[(bit >> 3)..], bit & 7, output[written..]);
                    written += count;
                    bit += 8 * count;
                }
                continue;
            }

            if (symbol == 256)
            {
                if (final)
                    return (bit + 7) / 8 == data.Length - 4 && written == output.Length &&
                        Adler32(output) == BinaryPrimitives.ReadUInt32BigEndian(data[^4..]);

                // Blocks share the output window, including matches that
                // cross a block boundary. Only the final block is padded.
                if (end - bit < 3) return false;
                int header = Peek(data, bit);
                if ((header & 6) != 2) return false;
                final = (header & 1) != 0;
                bit += 3;
                continue;
            }

            if (!CopyMatch(symbol, data, ref bit, end, output, ref written, default)) return false;
        }
        return false;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool CopyMatch(int symbol, ReadOnlySpan<byte> data, ref int bit, int end,
        Span<byte> output, ref int written, ReadOnlySpan<ushort> distances)
    {
        if (symbol > 285 || bit >= end) return false;
        int index = symbol - 257;
        int extra = index is < 8 or 28 ? 0 : (index >> 2) - 1;
        int length = Lengths[index] + (Peek(data, bit) & ((1 << extra) - 1));
        bit += extra;
        if (length > output.Length - written || bit >= end) return false;

        int distanceCode;
        if (distances.IsEmpty)
        {
            distanceCode = DistanceCodes[Peek(data, bit) & 31];
            bit += 5;
        }
        else
        {
            int code = distances[Peek(data, bit) & (distances.Length - 1)];
            distanceCode = code & 511;
            bit += code >> 9;
        }
        if (distanceCode >= 30 || bit >= end) return false;
        int distance = distanceCode + 1;
        if (distanceCode >= 4)
        {
            extra = (distanceCode >> 1) - 1;
            distance = 1 + ((2 + (distanceCode & 1)) << extra) + (Peek(data, bit) & ((1 << extra) - 1));
            bit += extra;
        }
        if (distance > written) return false;
        // Copies can overlap. Double the available prefix on each step.
        int start = written - distance;
        while (length > 0)
        {
            int n = Math.Min(written - start, length);
            output.Slice(start, n).CopyTo(output[written..]);
            written += n;
            length -= n;
        }
        return true;
    }

    private static Vector128<byte> ReverseNibbles =>
        Vector128.Create((byte)0, 8, 4, 12, 2, 10, 6, 14, 1, 9, 5, 13, 3, 11, 7, 15);

    // Fixed codes for literals 0..143 occupy exactly eight bits. Align
    // adjacent pairs with two overlapping loads, then reverse bits in each
    // byte. The check for 256 remaining bits leaves a lookahead byte in
    // the input even for an unaligned run. Stop at any other prefix.
    private static int Literals32(ReadOnlySpan<byte> data, int shift, Span<byte> output)
    {
        var even = Vector256.Create(data).AsUInt16() >> shift;
        var odd = Vector256.Create(data[1..]).AsUInt16() >> shift;
        var aligned = ((even & Vector256.Create((ushort)255)) | (odd << 8)).AsByte();
        var reverse = Vector256.Create(ReverseNibbles, ReverseNibbles);
        var mask = Vector256.Create((byte)15);
        var low = Avx2.Shuffle(reverse, aligned & mask);
        var high = Avx2.Shuffle(reverse, (aligned.AsUInt16() >> 4).AsByte() & mask);
        var values = (high | (low.AsUInt16() << 4).AsByte()) - Vector256.Create((byte)48);
        uint stop = Vector256.GreaterThan(values, Vector256.Create((byte)143)).ExtractMostSignificantBits();
        values.CopyTo(output);
        return BitOperations.TrailingZeroCount(stop);
    }

    // With only one load the final lane has no lookahead byte.
    private static int Literals(ReadOnlySpan<byte> data, int shift, Span<byte> output)
    {
        var input = Vector128.Create(data);
        var even = input.AsUInt16() >> shift;
        var odd = Sse2.ShiftRightLogical128BitLane(input, 1).AsUInt16() >> shift;
        var aligned = ((even & Vector128.Create((ushort)255)) | (odd << 8)).AsByte();
        var reverse = ReverseNibbles;
        var mask = Vector128.Create((byte)15);
        var low = Ssse3.Shuffle(reverse, aligned & mask);
        var high = Ssse3.Shuffle(reverse, (aligned.AsUInt16() >> 4).AsByte() & mask);
        var values = (high | (low.AsUInt16() << 4).AsByte()) - Vector128.Create((byte)48);
        uint stop = Vector128.GreaterThan(values, Vector128.Create((byte)143)).ExtractMostSignificantBits();
        // Only advance by valid literals. The last lane lacks a lookahead
        // byte, and any unconsumed output will be overwritten.
        values.CopyTo(output);
        return BitOperations.TrailingZeroCount(stop | (1u << 15));
    }

    // Only called before the four-byte checksum. Speculative bits in the
    // checksum cannot be consumed by a valid end-of-block marker.
    private static int Peek(ReadOnlySpan<byte> data, int bit) =>
        (int)(BinaryPrimitives.ReadUInt32LittleEndian(data[(bit >> 3)..]) >> (bit & 7));

    internal static uint Adler32(ReadOnlySpan<byte> bytes, uint seed = 1)
    {
        uint a = seed & 65535, b = seed >> 16;
        while (!bytes.IsEmpty)
        {
            // At most 5552 bytes can be accumulated without overflowing b.
            int count = Math.Min(bytes.Length, 5552);
            var chunk = bytes[..count];
            if (Ssse3.IsSupported && count >= 32)
            {
                // In each 16-byte group, the first byte contributes 16
                // times to b and the last contributes once. Prior groups
                // contribute their entire sum 16 times per later group.
                var weights = Vector128.Create((sbyte)16, 15, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1);
                var sums = Vector128<uint>.Zero;
                var prior = Vector128<uint>.Zero;
                var weighted = Vector128<uint>.Zero;
                while (chunk.Length >= 16)
                {
                    var block = Vector128.Create(chunk);
                    prior += sums;
                    sums += Sse2.SumAbsoluteDifferences(block, Vector128<byte>.Zero).AsUInt32();
                    var pairs = Ssse3.MultiplyAddAdjacent(block, weights);
                    weighted += Sse2.MultiplyAddAdjacent(pairs, Vector128<short>.One).AsUInt32();
                    chunk = chunk[16..];
                }
                b += (uint)(count - chunk.Length) * a + Vector128.Sum(weighted + (prior << 4));
                a += Vector128.Sum(sums);
            }
            foreach (byte value in chunk)
            {
                a += value;
                b += a;
            }
            a %= 65521;
            b %= 65521;
            bytes = bytes[count..];
        }
        return b << 16 | a;
    }
}
