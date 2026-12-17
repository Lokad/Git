using System.Buffers.Binary;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.X86;
using Words = System.Runtime.Intrinsics.Vector512<uint>;

namespace Lokad.Git;

// Check small excluded commits sixteen at a time on the calling thread.
// Each lane hashes a separate canonical Git object, including its length.
// FIPS 180-4 sections 5.1.1 and 6.1.2, with no shared state between lanes.
internal ref struct CommitBatch
{
    private const int Width = 16;
    private const int ShortStride = 5 * 64;
    private const int LongStride = 24 * 64;

    [InlineArray(Width * ShortStride)]
    private struct Buffer { private byte _first; }

    [InlineArray(Width * LongStride)]
    private struct LongBuffer { private byte _first; }

    [InlineArray(Width)]
    private struct Entries { private (ObjectId Id, int End) _first; }

    // A long message would extend every lane in the same batch.
    // Keep the common one-to-five-block commits together.
    private Buffer _buffer;
    private LongBuffer _large;
    private Group _short, _long;

    internal void Add(ObjectId id, ReadOnlySpan<byte> payload)
    {
        // Reserve 9 bytes for padding and 11 or 12 bytes for the header.
        if (!Avx2.IsSupported || !Ssse3.IsSupported || id.Format != GitObjectFormat.Sha1 || payload.Length > LongStride - 21)
            GitObject.VerifyPayload(id, GitObjectKind.Commit, payload);
        else if (payload.Length <= ShortStride - 20)
            _short.Add(id, payload, _buffer);
        else
            _long.Add(id, payload, _large);
    }

    internal void Flush()
    {
        _short.Flush(_buffer);
        _long.Flush(_large);
    }

    private struct Group
    {
        private Entries _entries;
        private int _count, _max;

        internal void Add(ObjectId id, ReadOnlySpan<byte> payload, Span<byte> buffer)
        {
            int stride = buffer.Length / Width;
            Span<byte> bytes = buffer.Slice(_count * stride, stride);
            int start = GitObject.WriteHeader(bytes, GitObjectKind.Commit, payload.Length);
            int length = start + payload.Length;
            int end = (length + 9 + 63) & ~63;
            payload.CopyTo(bytes[start..]);
            bytes[length] = 0x80;
            bytes[(length + 1)..(end - 4)].Clear();
            BinaryPrimitives.WriteUInt32BigEndian(bytes[(end - 4)..], (uint)length * 8);
            _entries[_count++] = (id, end);
            _max = Math.Max(end, _max);
            if (_count == Width) Flush(buffer);
        }

        private static void Transpose(ReadOnlySpan<Vector128<uint>> input, int offset, Span<Words> words)
        {
            // Transpose a four-by-four tile at a time. Interleave pairs
            // of 32-bit words, then pairs of 64-bit halves to collect
            // one big-endian word from each of four messages.
            int step = input.Length / Width;
            var swap = Vector128.Create((byte)3, 2, 1, 0, 7, 6, 5, 4, 11, 10, 9, 8, 15, 14, 13, 12);
            var rows = MemoryMarshal.Cast<Words, Vector128<uint>>(words);
            for (int group = 0; group < 4; group++)
            for (int i = 0; i < 4; i++)
            {
                int j = i + offset / 16 + group * 4 * step;
                var x0 = input[j];
                var x1 = input[j + step];
                var x2 = input[j + 2 * step];
                var x3 = input[j + 3 * step];
                var a0 = Sse2.UnpackLow(x0, x1).AsUInt64();
                var a1 = Sse2.UnpackHigh(x0, x1).AsUInt64();
                var a2 = Sse2.UnpackLow(x2, x3).AsUInt64();
                var a3 = Sse2.UnpackHigh(x2, x3).AsUInt64();
                int p = 16 * i + group;
                rows[p] = Ssse3.Shuffle(Sse2.UnpackLow(a0, a2).AsByte(), swap).AsUInt32();
                rows[p + 4] = Ssse3.Shuffle(Sse2.UnpackHigh(a0, a2).AsByte(), swap).AsUInt32();
                rows[p + 8] = Ssse3.Shuffle(Sse2.UnpackLow(a1, a3).AsByte(), swap).AsUInt32();
                rows[p + 12] = Ssse3.Shuffle(Sse2.UnpackHigh(a1, a3).AsByte(), swap).AsUInt32();
            }
        }

        internal void Flush(ReadOnlySpan<byte> buffer)
        {
            if (_count == 0) return;
            var h0 = Vector512.Create(0x67452301u);
            var h1 = Vector512.Create(0xefcdab89u);
            var h2 = Vector512.Create(0x98badcfeu);
            var h3 = Vector512.Create(0x10325476u);
            var h4 = Vector512.Create(0xc3d2e1f0u);
            Span<Words> words = stackalloc Words[16];
            var input = MemoryMarshal.Cast<byte, Vector128<uint>>(buffer);
            for (int offset = 0; offset < _max; offset += 64)
            {
                Transpose(input, offset, words);

                Words a = h0, b = h1, c = h2, d = h3, e = h4;
                for (int i = 0; i < 16; i++) Round(words[i], (b & c) | (~b & d), 0x5a827999);
                for (int i = 16; i < 20; i++) Round(Expand(words, i), (b & c) | (~b & d), 0x5a827999);
                for (int i = 20; i < 40; i++) Round(Expand(words, i), b ^ c ^ d, 0x6ed9eba1);
                for (int i = 40; i < 60; i++) Round(Expand(words, i), (b & c) | ((b | c) & d), 0x8f1bbcdc);
                for (int i = 60; i < 80; i++) Round(Expand(words, i), b ^ c ^ d, 0xca62c1d6);

                // FIPS 180-4 section 6.1.3. Only the last sixteen words
                // are needed. Replace W[i-16] after consuming it.
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                static Words Expand(Span<Words> values, int i)
                {
                    var x = values[(i - 3) & 15] ^ values[(i - 8) & 15] ^ values[(i - 14) & 15] ^ values[i & 15];
                    Words next = Avx512F.IsSupported ? Avx512F.RotateLeft(x, 1) : (x << 1) | (x >> 31);
                    values[i & 15] = next;
                    return next;
                }

                h0 += a;
                h1 += b;
                h2 += c;
                h3 += d;
                h4 += e;
                // Each lane is checked at its own last block. Later values in
                // that lane, and unused lanes in a partial batch, are ignored.
                for (int i = 0; i < _count; i++)
                {
                    if (_entries[i].End != offset + 64) continue;
                    if (!_entries[i].Id.MatchesSha1(h0[i], h1[i], h2[i], h3[i], h4[i]))
                        throw new InvalidDataException("Git object hash mismatch.");
                }

                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                void Round(Words word, Words f, uint k)
                {
                    Words rotated = Avx512F.IsSupported ? Avx512F.RotateLeft(a, 5) : (a << 5) | (a >> 27);
                    Words next = rotated + f + (e + word + Vector512.Create(k));
                    e = d;
                    d = c;
                    c = Avx512F.IsSupported ? Avx512F.RotateLeft(b, 30) : (b << 30) | (b >> 2);
                    b = a;
                    a = next;
                }
            }
            _count = _max = 0;
        }
    }
}
