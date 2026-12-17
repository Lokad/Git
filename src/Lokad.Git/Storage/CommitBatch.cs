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
    private const int Stride = 5 * 64;

    [InlineArray(Width * Stride)]
    private struct Buffer { private byte _first; }

    [InlineArray(Width)]
    private struct Entries { private (ObjectId Id, int End) _first; }

    private Buffer _buffer;
    private Entries _entries;
    private int _count, _max;

    internal void Add(ObjectId id, ReadOnlySpan<byte> payload)
    {
        // At most 11 header bytes ("commit 300\0") and 9 bytes of padding.
        if (!Avx2.IsSupported || id.Format != GitObjectFormat.Sha1 || payload.Length > Stride - 20)
        {
            GitObject.VerifyPayload(id, GitObjectKind.Commit, payload);
            return;
        }

        Span<byte> bytes = _buffer[(_count * Stride)..][..Stride];
        int start = GitObject.WriteHeader(bytes, GitObjectKind.Commit, payload.Length);
        int length = start + payload.Length;
        int end = (length + 9 + 63) & ~63;
        payload.CopyTo(bytes[start..]);
        bytes[length] = 0x80;
        bytes[(length + 1)..(end - 4)].Clear();
        BinaryPrimitives.WriteUInt32BigEndian(bytes[(end - 4)..], (uint)length * 8);
        _entries[_count++] = (id, end);
        _max = Math.Max(end, _max);
        if (_count == Width) Flush();
    }

    internal void Flush()
    {
        if (_count == 0) return;
        var h0 = Vector512.Create(0x67452301u);
        var h1 = Vector512.Create(0xefcdab89u);
        var h2 = Vector512.Create(0x98badcfeu);
        var h3 = Vector512.Create(0x10325476u);
        var h4 = Vector512.Create(0xc3d2e1f0u);
        Span<Words> words = stackalloc Words[80];
        Span<byte> digest = stackalloc byte[20];
        var input = MemoryMarshal.Cast<byte, uint>(_buffer[..]);
        for (int offset = 0; offset < _max; offset += 64)
        {
            // Transpose one block per lane into sixteen big-endian words.
            const int step = Stride / 4;
            var swap = Vector128.Create((byte)3, 2, 1, 0, 7, 6, 5, 4, 11, 10, 9, 8, 15, 14, 13, 12);
            var rows = MemoryMarshal.Cast<Words, Vector256<uint>>(words);
            for (int group = 0; group < 2; group++)
            for (int i = 0; i < 16; i++)
            {
                int j = i + offset / 4 + group * 8 * step;
                var x = Vector256.Create(input[j], input[j + step], input[j + 2 * step], input[j + 3 * step],
                    input[j + 4 * step], input[j + 5 * step], input[j + 6 * step], input[j + 7 * step]);
                rows[2 * i + group] = Avx2.Shuffle(x.AsByte(), Vector256.Create(swap, swap)).AsUInt32();
            }
            for (int i = 16; i < words.Length; i++)
            {
                var x = words[i - 3] ^ words[i - 8] ^ words[i - 14] ^ words[i - 16];
                words[i] = Avx512F.IsSupported ? Avx512F.RotateLeft(x, 1) : (x << 1) | (x >> 31);
            }

            Words a = h0, b = h1, c = h2, d = h3, e = h4;
            for (int i = 0; i < 20; i++) Round(words[i], (b & c) | (~b & d), 0x5a827999);
            for (int i = 20; i < 40; i++) Round(words[i], b ^ c ^ d, 0x6ed9eba1);
            for (int i = 40; i < 60; i++) Round(words[i], (b & c) | ((b | c) & d), 0x8f1bbcdc);
            for (int i = 60; i < 80; i++) Round(words[i], b ^ c ^ d, 0xca62c1d6);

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
                BinaryPrimitives.WriteUInt32BigEndian(digest, h0[i]);
                BinaryPrimitives.WriteUInt32BigEndian(digest[4..], h1[i]);
                BinaryPrimitives.WriteUInt32BigEndian(digest[8..], h2[i]);
                BinaryPrimitives.WriteUInt32BigEndian(digest[12..], h3[i]);
                BinaryPrimitives.WriteUInt32BigEndian(digest[16..], h4[i]);
                if (new ObjectId(digest) != _entries[i].Id)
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
