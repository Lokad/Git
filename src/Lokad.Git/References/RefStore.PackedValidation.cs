using System.Buffers.Binary;
using System.Runtime.Intrinsics;

namespace Lokad.Git;

internal sealed partial class RefStore
{
    // SHA-256 names use 24 extra hex digits per object. Give both formats
    // the same allowance for ref names, with an absolute 11 MiB ceiling.
    internal static bool CacheableTable(GitObjectFormat format, int bytes, int entries) =>
        entries <= 131072 && bytes <= 8 * 1024 * 1024 + (format == GitObjectFormat.Sha256 ? 24 * entries : 0);

    private static readonly System.Buffers.SearchValues<byte> SimpleTail =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_"u8);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool IsSimplePackedSuffix(ReadOnlySpan<byte> tail)
    {
        if (tail.Length != sizeof(ulong)) return false;
        if (!Vector128.IsHardwareAccelerated) return !tail.ContainsAnyExcept(SimpleTail);

        // Broadcast exactly eight bytes. Case folding maps both ASCII
        // alphabets to a-z. Unsigned subtraction sends values below each
        // range past its upper bound.
        var bytes = Vector128.Create(BinaryPrimitives.ReadUInt64LittleEndian(tail)).AsByte();
        var folded = bytes | Vector128.Create((byte)0x20);
        var letters = Vector128.LessThanOrEqual(folded - Vector128.Create((byte)'a'), Vector128.Create((byte)25));
        var digits = Vector128.LessThanOrEqual(bytes - Vector128.Create((byte)'0'), Vector128.Create((byte)9));
        var marks = Vector128.Equals(bytes, Vector128.Create((byte)'-')) |
            Vector128.Equals(bytes, Vector128.Create((byte)'_'));
        return (letters | digits | marks) == Vector128<byte>.AllBitsSet;
    }

    private sealed partial class PackedTable
    {
        // Keep the AVX2 ID check separate from the precompiled span helpers.
        // Inlining it into the scan is costly on .NET 10 with ReadyToRun.
#if NET10_0
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        private static void ValidateId(ReadOnlySpan<byte> id, GitObjectFormat format) =>
            ObjectId.ValidateHeader(id, format);

        private static readonly System.Buffers.SearchValues<byte> SimpleName =
            System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_/"u8);

        private static readonly System.Buffers.SearchValues<byte> DottedName =
            System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_/."u8);

        // For common namespaces the ASCII subset rules out all special
        // sequences except these. Defer any .lock to RefName so it can
        // distinguish a forbidden component suffix from e.g. .lock-file.
        private static bool IsValidDottedName(ReadOnlySpan<byte> name) =>
            !name.ContainsAnyExcept(DottedName) && name[^1] != '.' && name[^1] != '/' &&
            name.IndexOf("//"u8) < 0 && name.IndexOf("/."u8) < 0 &&
            name.IndexOf(".."u8) < 0 && name.IndexOf(".lock"u8) < 0;

        private static bool IsCommonName(ReadOnlySpan<byte> name) =>
            name.StartsWith("refs/remotes/"u8) || name.StartsWith("refs/heads/"u8) || name.StartsWith("refs/tags/"u8);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static uint SimpleStopMask(Vector256<byte> bytes)
        {
            var folded = bytes | Vector256.Create((byte)0x20);
            var letters = Vector256.LessThanOrEqual(folded - Vector256.Create((byte)'a'), Vector256.Create((byte)25));
            var digits = Vector256.LessThanOrEqual(bytes - Vector256.Create((byte)'0'), Vector256.Create((byte)9));
            var marks = Vector256.Equals(bytes, Vector256.Create((byte)'-')) |
                Vector256.Equals(bytes, Vector256.Create((byte)'_'));
            var separators = Vector256.Equals(bytes, Vector256.Create((byte)'/'));

            // Stop at the first other byte or second consecutive slash.
            // Bytes from the following record cannot affect that position.
            uint slashes = separators.ExtractMostSignificantBits();
            return ~(letters | digits | marks | separators).ExtractMostSignificantBits() | (slashes & (slashes << 1));
        }

        // Check a short name and find its newline in one pass. Include the
        // last slash of refs/tags/ so an empty first component is visible.
        // Inlining this into the scan slows fixed-width runs on .NET 10.
#if NET10_0
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        private static bool TrySimpleLength(ReadOnlySpan<byte> line, out int length)
        {
            length = 0;
            const int start = 9;
            if (!Vector256.IsHardwareAccelerated || line.Length < start + Vector256<byte>.Count) return false;
            var bytes = Vector256.Create(line.Slice(start, Vector256<byte>.Count));
            uint stop = SimpleStopMask(bytes);
            if (stop == 0) return false;
            length = start + System.Numerics.BitOperations.TrailingZeroCount(stop);
            return line[length] == '\n' && line[length - 1] != '/' && IsCommonName(line);
        }

        // Cover the longest common namespace, refs/remotes/. Include
        // its final byte in the scan so a doubled slash cannot straddle it.
        private const int PrefixLength = 13;
        private const int ScanStart = PrefixLength - 1;
        private const int ScanBytes = ScanStart + 32;

        private static bool ConsumeUneven(ref ReadOnlySpan<byte> remaining, GitObjectFormat format, int width,
            ref int end, ref int count)
        {
            int start = width + 1;
            var previous = remaining[start..];
            var prefix = previous[..PrefixLength];
            var prior = Vector256.Create(previous.Slice(ScanStart, Vector256<byte>.Count));
            while (remaining.Length - end - 1 >= start + ScanBytes)
            {
                var next = remaining[(end + 1)..];
                var line = next[start..];
                if (line[end - start] == '\n' || next[0] < '0' || next[0] == '^' || next[width] != ' ' ||
                    !line[..PrefixLength].SequenceEqual(prefix)) break;
                var bytes = Vector256.Create(line.Slice(ScanStart, Vector256<byte>.Count));
                uint stop = SimpleStopMask(bytes);
                if (stop == 0) break;
                int length = ScanStart + System.Numerics.BitOperations.TrailingZeroCount(stop);
                if (line[length] != '\n' || line[length - 1] == '/') break;
                ValidateId(next[..width], format);

                // LF sorts before every simple name byte. If the names
                // match up to the new LF, the new name is equal or shorter.
                uint diff = ~Vector256.Equals(bytes, prior).ExtractMostSignificantBits();
                int first = System.Numerics.BitOperations.TrailingZeroCount(diff) + ScanStart;
                if (first >= length || line[first] <= previous[first]) return false;
                remaining = next;
                previous = line;
                prior = bytes;
                end = start + length;
                count++;
            }
            return true;
        }

        // Two simple names match up to their last eight bytes. Leave remaining
        // at the last matching record so the caller can check for a peeled ID.
        private static bool ConsumeRun(ref ReadOnlySpan<byte> remaining, GitObjectFormat format, int width, int end,
            ReadOnlySpan<byte> previous, ref int count)
        {
            const int tailLength = sizeof(ulong);
            int start = end - tailLength;
            ulong last = BinaryPrimitives.ReadUInt64BigEndian(remaining.Slice(start, tailLength));
            if (last <= BinaryPrimitives.ReadUInt64BigEndian(previous[^tailLength..])) return false;
            int stride = end + 1;
            if (remaining.Length - stride < stride) return true;

            // If IDs repeat, try the whole verified prefix first. Every
            // change still requires a matching separator and a valid ID.
            bool repeated = remaining[width - 1] == remaining[stride + width - 1] &&
                remaining[..width].SequenceEqual(remaining.Slice(stride, width));
            var prefix = remaining[..start];
            while (remaining.Length - stride >= stride)
            {
                var next = remaining[stride..];
                if (next[end] != '\n') break;
                if (!repeated || !next[..start].SequenceEqual(prefix))
                {
                    if (next[0] < '0' || next[0] == '^' ||
                        !next[width..start].SequenceEqual(prefix[width..])) break;
                    ValidateId(next[..width], format);
                    prefix = next[..start];
                }
                var tail = next.Slice(start, tailLength);
                if (!IsSimplePackedSuffix(tail)) break;

                // Big-endian order is byte order for equal-length tails.
                ulong order = BinaryPrimitives.ReadUInt64BigEndian(tail);
                if (order <= last) return false;
                last = order;
                remaining = next;
                count++;
            }
            return true;
        }

        // Compare from the end of the ID through the first LF, inclusive.
        // Differences beyond that LF belong to the following record.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int MatchingTail(ReadOnlySpan<byte> old, ReadOnlySpan<byte> current)
        {
            if (Vector256.IsHardwareAccelerated && old.Length >= 64 && current.Length >= 64)
            {
                var a = Vector256.Create(old[..32]);
                var b = Vector256.Create(old.Slice(32, 32));
                var lf = Vector256.Create((byte)'\n');
                ulong lines = Vector256.Equals(a, lf).ExtractMostSignificantBits() |
                    ((ulong)Vector256.Equals(b, lf).ExtractMostSignificantBits() << 32);
                if (lines != 0)
                {
                    ulong same = Vector256.Equals(a, Vector256.Create(current[..32])).ExtractMostSignificantBits() |
                        ((ulong)Vector256.Equals(b, Vector256.Create(current.Slice(32, 32))).ExtractMostSignificantBits() << 32);
                    int end = System.Numerics.BitOperations.TrailingZeroCount(lines);
                    return end < System.Numerics.BitOperations.TrailingZeroCount(~same) ? end + 1 : 0;
                }
            }
            int length = old.IndexOf((byte)'\n') + 1;
            return current[..length].SequenceEqual(old[..length]) ? length : 0;
        }

        // Related repositories can have the same names in the same order
        // with different IDs. Only borrow the immutable bytes. Check every
        // ID and compare all other bytes, including separators and newlines.
        private static void ValidateMatchingPrefix(ReadOnlySpan<byte> table, GitObjectFormat format,
            ref int start, ref int count)
        {
            if (table.Length < LargeTableBytes || !Recent.TryGetTarget(out var prior) ||
                prior.Format != format || prior.Start != start || prior.PublishedBytes() is not { } valid ||
                table.Length != valid.Length || !table[..start].SequenceEqual(valid.AsSpan(0, start))) return;

            // Fixed-width runs are cheaper to check directly. Sample the
            // first few line lengths before reading a second table in full.
            int scan = start, changes = 0, lastLength = 0;
            for (int i = 0; i < 10 && scan < valid.Length; i++)
            {
                int length = valid.AsSpan(scan).IndexOf((byte)'\n') + 1;
                if (length != lastLength) changes++;
                scan += length;
                lastLength = length;
            }
            if (changes < 5) return;

            int width = 2 * format.ByteLength();
            int offset = start, previous = start, matched = 0;
            while (offset < table.Length)
            {
                int line = offset;
                bool peel = valid[offset] == '^';
                if (peel)
                {
                    if (table[offset] != '^') break;
                    offset++;
                }
                int length = MatchingTail(valid.AsSpan(offset + width), table[(offset + width)..]);
                if (length == 0 || table[offset] < '0' || table[offset] == '^') break;
                ValidateId(table.Slice(offset, width), format);
                if (!peel)
                {
                    previous = line;
                    matched++;
                }
                offset += width + length;
            }

            // Revisit the last direct record on a mismatch. Its name must
            // sort before the next one, and its peeled ID may have changed.
            start = offset == table.Length ? offset : previous;
            count = offset == table.Length ? matched : Math.Max(0, matched - 1);
        }

        // Validate the table at open, but decode only the requested records.
        // Defer unusual layouts, replacements and names beyond FindRecord's
        // key buffer to the general parser, which also handles unsorted files.
        private static bool ValidateSorted(ReadOnlySpan<byte> table, int start, GitObjectFormat format, out int count)
        {
            count = 0;
            if (!System.Text.Ascii.IsValid(table[..start]) || table[..start].Contains((byte)0)) return false;
            ValidateMatchingPrefix(table, format, ref start, ref count);
            int width = 2 * format.ByteLength();
            const int tailLength = sizeof(ulong);
            bool previousSimple = false;
            ReadOnlySpan<byte> previous = default;
            var remaining = table[start..];
            while (!remaining.IsEmpty)
            {
                // Defer blank lines and comments before parsing a fixed-width ID.
                if (remaining.Length <= width || remaining[0] < '0' || remaining[width] != ' ') return false;
                ValidateId(remaining[..width], format);
                // Try the previous line length. The validated ID, identical
                // prefix (including the namespace) and simple suffix exclude
                // any earlier newline. The suffix cannot add dots or slashes.
                int end = width + 1 + previous.Length;
                ReadOnlySpan<byte> name;
                if (previousSimple && remaining.Length > end && remaining[end] == '\n' &&
                    (previous.Length >= "refs/remotes/"u8.Length + tailLength ||
                     (previous.Length >= "refs/tags/"u8.Length + tailLength && !previous[^tailLength..].Contains((byte)'/'))) &&
                    remaining.Slice(width + 1, previous.Length - tailLength).SequenceEqual(previous[..^tailLength]) &&
                    IsSimplePackedSuffix(remaining.Slice(end - tailLength, tailLength)))
                {
                    if (!ConsumeRun(ref remaining, format, width, end, previous, ref count)) return false;
                    name = remaining[(width + 1)..end];
                }
                else if (TrySimpleLength(remaining[(width + 1)..], out int simpleLength))
                {
                    end = width + 1 + simpleLength;
                    name = remaining[(width + 1)..end];
                    if (name.SequenceCompareTo(previous) <= 0) return false;
                    // Leave equal lengths to the fixed-width run above.
                    if (simpleLength >= PrefixLength && remaining.Length - end - 1 >= width + 1 + ScanBytes &&
                        remaining[2 * end + 1] != '\n')
                    {
                        if (!ConsumeUneven(ref remaining, format, width, ref end, ref count)) return false;
                        name = remaining[(width + 1)..end];
                    }
                    previousSimple = true;
                }
                else
                {
                    // The ID and separator have already been checked.
                    int length = remaining[(width + 1)..].IndexOf((byte)'\n');
                    if (length < 0) return false;
                    end = width + 1 + length;
                    name = remaining[(width + 1)..end].TrimEnd((byte)'\r');
                    if (name.Length > 512 || name.SequenceCompareTo(previous) <= 0) return false;
                    // Skip only the length of the shortest known namespace.
                    int startOfName = "refs/tags/"u8.Length;
                    bool common = IsCommonName(name);
                    if (!common || name[startOfName..].ContainsAnyExcept(SimpleName))
                    {
                        if (name.StartsWith("refs/replace/"u8)) return false;
                        previousSimple = false;
                        if ((!common || !IsValidDottedName(name)) &&
                            RefName.FromStorage(MetadataFile.Decode(name)).IsPrivate) return false;
                    }
                    else
                    {
                        if (name[^1] == '/' || name.IndexOf("//"u8) >= 0) return false;
                        previousSimple = true;
                    }
                }
                previous = name;
                count++;
                remaining = remaining[(end + 1)..];
                if (!remaining.IsEmpty && remaining[0] == '^')
                {
                    end = remaining.IndexOf((byte)'\n');
                    if (end < 1) return false;
                    ValidateId(remaining[1..end].TrimEnd((byte)'\r'), format);
                    remaining = remaining[(end + 1)..];
                }
            }
            return CacheableTable(format, table.Length, count);
        }
    }
}
