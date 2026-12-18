using System.Buffers.Binary;
using System.Numerics;
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;

namespace Lokad.Git;

internal static partial class SmallInflater
{
    private const int MaxBits = 10;
    private static readonly ushort[] Reversed = ReverseTable();
    private static ReadOnlySpan<byte> Order => [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];

    private static ushort[] ReverseTable()
    {
        var table = new ushort[1 << MaxBits];
        for (int i = 1; i < table.Length; i++)
            table[i] = (ushort)((table[i >> 1] >> 1) | ((i & 1) << (MaxBits - 1)));
        return table;
    }

    // RFC 1951 section 3.2.2. Assign canonical codes in increasing
    // length, breaking ties by symbol number. Leave unsupported trees
    // and single-code alphabets to zlib.
    private static bool Build(ReadOnlySpan<byte> lengths, Span<ushort> table)
    {
        if (!Vector128.IsHardwareAccelerated) return BuildScalar(lengths, table);
        int max = BitOperations.Log2((uint)table.Length);
        if (lengths.ContainsAnyExceptInRange((byte)0, (byte)max)) return false;

        // At most 286 symbols. Zero padding cannot match a code length.
        Span<byte> padded = stackalloc byte[320];
        int end = (lengths.Length + 63) & ~63;
        padded[(end - 64)..end].Clear();
        lengths.CopyTo(padded);

        table.Clear();
        int next = 0;
        for (int bits = 1; bits <= max; bits++)
        {
            // DEFLATE sends codes most significant bit first. After
            // reversing them for lookup, the extra bit is the high bit.
            // Copy shorter codes once to cover both values of that bit.
            int size = 1 << bits;
            next <<= 1;
            if (next != 0) table[..(size / 2)].CopyTo(table[(size / 2)..]);
            var target = Vector512.Create((byte)bits);
            for (int i = 0; i < end; i += 64)
            {
                var chunk = Vector512.Create(padded[i..]);
                ulong matches = Vector512.Equals(chunk, target).ExtractMostSignificantBits();
                if (!Assign(table, bits, i, matches, ref next)) return false;
            }
        }
        // Reject incomplete trees before decoding any symbol.
        return next == table.Length;
    }

    // The code-length and distance alphabets have at most 19 and 30
    // symbols. The caller pads each alphabet to one 32-byte vector.
    // Return the size of the populated lookup table, or zero on failure.
    private static int BuildSmall(ReadOnlySpan<byte> lengths, Span<ushort> table, int narrowBits)
    {
        int max = BitOperations.Log2((uint)table.Length);
        var values = Vector256.Create(lengths);
        if (Vector256.GreaterThanAny(values, Vector256.Create((byte)max))) return 0;
        if (!Vector256.GreaterThanAny(values, Vector256.Create((byte)narrowBits)))
        {
            max = narrowBits;
            table = table[..(1 << narrowBits)];
        }
        if (!Vector128.IsHardwareAccelerated) return BuildScalar(lengths, table) ? table.Length : 0;

        int next = 0;
        for (int bits = 1; bits <= max; bits++)
        {
            int size = 1 << bits;
            next <<= 1;
            if (next != 0) table[..(size / 2)].CopyTo(table[(size / 2)..]);
            uint matches = Vector256.Equals(values, Vector256.Create((byte)bits)).ExtractMostSignificantBits();
            if (!Assign(table, bits, 0, matches, ref next)) return 0;
        }
        return next == table.Length ? table.Length : 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool Assign(Span<ushort> table, int bits, int first, ulong matches, ref int next)
    {
        if (next + BitOperations.PopCount(matches) > (1 << bits)) return false;
        while (matches != 0)
        {
            int slot = Reversed[next++] >> (MaxBits - bits);
            int symbol = first + BitOperations.TrailingZeroCount(matches);
            table[slot] = (ushort)((bits << 9) | symbol);
            matches &= matches - 1;
        }
        return true;
    }

    private static bool BuildScalar(ReadOnlySpan<byte> lengths, Span<ushort> table)
    {
        Span<int> codes = stackalloc int[MaxBits + 1];
        codes.Clear();
        Span<ushort> symbols = stackalloc ushort[286];
        int used = 0, max = BitOperations.Log2((uint)table.Length);
        for (int i = 0; i < lengths.Length; i++)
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
            int start = Reversed[codes[n]++] >> (MaxBits - n);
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
        // Zero the unused lanes of both small alphabets. The distance
        // alphabet starts immediately after the literal lengths.
        Span<byte> lengths = stackalloc byte[320];
        lengths[..32].Clear();
        lengths.Slice(literalCount, 32).Clear();

        // The 4 to 19 three-bit fields start one bit into byte four.
        // On very short inputs, the end check above limits the fields
        // to 32 bits. Mask unused entries in the 19-symbol alphabet.
        ulong fields = data.Length >= 12
            ? BinaryPrimitives.ReadUInt64LittleEndian(data[4..])
            : BinaryPrimitives.ReadUInt32LittleEndian(data[4..]);
        fields = (fields >> 1) & ((1UL << (3 * codeCount)) - 1);
        bit += 3 * codeCount;
        for (int i = 0; i < 19; i++)
        {
            lengths[Order[i]] = (byte)(fields & 7);
            fields >>= 3;
        }

        // A five-bit lookup suffices for many small alphabets. Keep
        // the seven-bit table available for the full DEFLATE range.
        Span<ushort> storage = stackalloc ushort[128];
        storage.Clear();
        int codeSize = BuildSmall(lengths[..32], storage, 5);
        if (codeSize == 0) return false;
        var codeTable = storage[..codeSize];
        int size = literalCount + distanceCount;
        for (int pos = 0; pos < size;)
        {
            if (bit >= end) return false;
            // Eight codes fit in 56 bits. Stop at a repeat symbol
            // (16..18) to check its extra bits.
            int code;
            if (end - bit >= 56 && size - pos >= 8)
            {
                ulong window = BinaryPrimitives.ReadUInt64LittleEndian(data[(bit >> 3)..]) >> (bit & 7);
                int run = 0;
                do
                {
                    code = codeTable[(int)window & (codeTable.Length - 1)];
                    if ((code & 16) != 0) break;
                    lengths[pos++] = (byte)code;
                    int width = code >> 9;
                    window >>= width;
                    bit += width;
                } while (++run < 8);
                if (run == 8) continue;
            }
            else code = codeTable[Peek(data, bit) & (codeTable.Length - 1)];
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
        // Keep the tables small for common eight-bit literals and
        // four-bit distances. Wider trees need more replicated entries.
        Span<ushort> allSymbols = stackalloc ushort[1 << MaxBits];
        Span<ushort> allDistances = stackalloc ushort[64];
        allDistances.Clear();
        int distanceSize = BuildSmall(lengths.Slice(literalCount, 32), allDistances, 4);
        if (distanceSize == 0) return false;
        var distances = allDistances[..distanceSize];
        var litLengths = lengths[..literalCount];
        int literalBits = !litLengths.ContainsAnyExceptInRange((byte)0, (byte)8) ? 8 :
            !litLengths.ContainsAnyExceptInRange((byte)0, (byte)9) ? 9 : MaxBits;
        var symbols = allSymbols[..(1 << literalBits)];
        if (lengths[256] == 0 || !Build(litLengths, symbols))
            return false;

        int runLimit = 56 / literalBits;
        int written = 0;
        while (bit < end)
        {
            // At least 56 bits remain after alignment. Reuse the first
            // non-literal code when the run stops at a match or end marker.
            int code;
            if (end - bit >= 56 && output.Length - written >= runLimit)
            {
                ulong window = BinaryPrimitives.ReadUInt64LittleEndian(data[(bit >> 3)..]) >> (bit & 7);
                int run = 0;
                do
                {
                    code = symbols[(int)window & (symbols.Length - 1)];
                    if ((code & 256) != 0) break;
                    output[written++] = (byte)code;
                    int width = code >> 9;
                    window >>= width;
                    bit += width;
                } while (++run < runLimit);
                if (run == runLimit) continue;
            }
            else code = symbols[Peek(data, bit) & (symbols.Length - 1)];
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
