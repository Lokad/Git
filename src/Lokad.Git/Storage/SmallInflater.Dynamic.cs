using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.Intrinsics;

namespace Lokad.Git;

internal static partial class SmallInflater
{
    private static readonly byte[] Reversed = ReverseTable();
    private static ReadOnlySpan<byte> Order => [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private static byte[] ReverseTable()
    {
        var table = new byte[256];
        for (int i = 1; i < table.Length; i++)
            table[i] = (byte)((table[i >> 1] >> 1) | ((i & 1) << 7));
        return table;
    }

    // RFC 1951 section 3.2.2. Assign canonical codes in symbol order,
    // then reverse for wire order and replicate over unused high bits.
    // The common case is a sparse alphabet with at most eight-bit codes.
    // Let zlib handle wider trees and degenerate single-code alphabets.
    private static bool Build(ReadOnlySpan<byte> lengths, Span<ushort> table)
    {
        Span<int> codes = stackalloc int[9];
        codes.Clear();
        Span<ushort> symbols = stackalloc ushort[286];
        int used = 0, max = BitOperations.Log2((uint)table.Length);
        // Most literal symbols are absent. Enumerate the nonzero
        // lengths in increasing symbol order, 32 positions at a time.
        int p = 0;
        if (Vector256.IsHardwareAccelerated)
        {
            for (; p <= lengths.Length - 32; p += 32)
            {
                var chunk = Vector256.Create(lengths[p..]);
                uint pending = ~Vector256.Equals(chunk, Vector256<byte>.Zero).ExtractMostSignificantBits();
                while (pending != 0)
                {
                    int i = p + BitOperations.TrailingZeroCount(pending);
                    int length = lengths[i];
                    if (length > max) return false;
                    codes[length]++;
                    symbols[used++] = (ushort)((length << 9) | i);
                    pending &= pending - 1;
                }
            }
        }
        for (int i = p; i < lengths.Length; i++)
        {
            int length = lengths[i];
            if (length == 0) continue;
            if (length > max) return false;
            codes[length]++;
            symbols[used++] = (ushort)((length << 9) | i);
        }
        int code = 0;
        for (int i = 1; i <= max; i++)
        {
            int count = codes[i];
            codes[i] = code;
            code = (code + count) << 1;
        }
        // Require an exact cover of the table before using any assigned code.
        if (code != 2 * table.Length) return false;
        foreach (ushort item in symbols[..used])
        {
            int n = item >> 9;
            int start = Reversed[codes[n]++ << (8 - n)];
            // Shorter codes have a power-of-two number of copies.
            int stride = 1 << n;
            if (stride == table.Length) table[start] = item;
            else
            {
                for (int j = start; j < table.Length; j += 2 * stride)
                {
                    table[j] = item;
                    table[j + stride] = item;
                }
            }
        }
        return true;
    }

    private static bool TryDynamic(ReadOnlySpan<byte> data, Span<byte> output)
    {
        // RFC 1951 section 3.2.7. Decode the code-length alphabet,
        // followed by the combined literal/length and distance lengths.
        int info = Peek(data, 19);
        int literalCount = 257 + (info & 31);
        int distanceCount = 1 + ((info >> 5) & 31);
        int codeCount = 4 + ((info >> 10) & 15);
        int bit = 33;
        int end = (data.Length - 4) * 8;
        if (literalCount > 286 || distanceCount > 30 || bit + 3 * codeCount >= end) return false;
        Span<byte> lengths = stackalloc byte[316];
        lengths[..19].Clear();
        for (int i = 0; i < codeCount; i++, bit += 3)
            lengths[Order[i]] = (byte)(Peek(data, bit) & 7);
        // A five-bit lookup suffices for many small alphabets. Keep
        // the seven-bit table available for the full DEFLATE range.
        Span<ushort> storage = stackalloc ushort[128];
        var codeTable = lengths[..19].ContainsAnyExceptInRange((byte)0, (byte)5) ? storage : storage[..32];
        if (!Build(lengths[..19], codeTable)) return false;
        int size = literalCount + distanceCount;
        for (int pos = 0; pos < size;)
        {
            if (bit >= end) return false;
            // Eight codes fit in 56 bits. Stop before a repeat symbol
            // (16..18) so the normal path can check its extra bits.
            if (end - bit >= 56 && size - pos >= 8)
            {
                ulong window = BinaryPrimitives.ReadUInt64LittleEndian(data[(bit >> 3)..]) >> (bit & 7);
                int run = 0;
                do
                {
                    int item = codeTable[(int)window & (codeTable.Length - 1)];
                    if ((item & 16) != 0) break;
                    lengths[pos++] = (byte)item;
                    int width = item >> 9;
                    window >>= width;
                    bit += width;
                } while (++run < 8);
                if (run == 8) continue;
            }
            int code = codeTable[Peek(data, bit) & (codeTable.Length - 1)];
            bit += code >> 9;
            int symbol = code & 511;
            if (symbol < 16)
            {
                lengths[pos++] = (byte)symbol;
                continue;
            }
            if (bit >= end || (pos == 0 && symbol == 16)) return false;
            int extra = symbol == 16 ? 2 : symbol == 17 ? 3 : 7;
            int count = (symbol == 18 ? 11 : 3) + (Peek(data, bit) & ((1 << extra) - 1));
            if (count > size - pos) return false;
            bit += extra;
            lengths.Slice(pos, count).Fill(symbol == 16 ? lengths[pos - 1] : (byte)0);
            pos += count;
        }
        Span<ushort> symbols = stackalloc ushort[256];
        Span<ushort> distances = stackalloc ushort[16];
        if (lengths[256] == 0 || !Build(lengths[..literalCount], symbols) ||
            !Build(lengths.Slice(literalCount, distanceCount), distances))
            return false;

        int written = 0;
        while (bit < end)
        {
            // Seven codes fit in one unaligned 64-bit load, even at
            // the maximum width. Leave a non-literal for the main loop.
            if (end - bit >= 56 && output.Length - written >= 7)
            {
                ulong window = BinaryPrimitives.ReadUInt64LittleEndian(data[(bit >> 3)..]) >> (bit & 7);
                int run = 0;
                do
                {
                    int item = symbols[(byte)window];
                    if ((item & 256) != 0) break;
                    output[written++] = (byte)item;
                    int width = item >> 9;
                    window >>= width;
                    bit += width;
                } while (++run < 7);
                if (run == 7) continue;
            }
            int code = symbols[Peek(data, bit) & 255];
            bit += code >> 9;
            int symbol = code & 511;
            if (symbol < 256)
            {
                if (written == output.Length) return false;
                output[written++] = (byte)symbol;
                continue;
            }
            if (symbol == 256)
                return (bit + 7) / 8 == data.Length - 4 && written == output.Length &&
                    Adler32(output) == BinaryPrimitives.ReadUInt32BigEndian(data[^4..]);
            if (!CopyMatch(symbol, data, ref bit, end, output, ref written, distances)) return false;
        }
        return false;
    }
}
