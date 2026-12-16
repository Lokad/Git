using System.Buffers.Binary;
using System.Numerics;

namespace Lokad.NGit;

// Single-block SHA-1 for Git object IDs only. For tiny objects (e.g. a
// one-entry tree), creating a framework hash context costs more than the
// 80 rounds. Larger objects and all SHA-256 use the framework provider.
internal static class SingleBlockSha1
{
    internal const int MaximumLength = 55;

    internal static int Hash(ReadOnlySpan<byte> message, Span<byte> digest)
    {
        if (message.Length > MaximumLength) throw new ArgumentOutOfRangeException(nameof(message));
        // FIPS 180-4, sections 5.1.1 and 6.1.2. Append one bit and
        // the big-endian bit length, whose upper 32 bits are always zero.
        Span<byte> block = stackalloc byte[64];
        block.Clear();
        message.CopyTo(block);
        block[message.Length] = 0x80;
        BinaryPrimitives.WriteUInt32BigEndian(block[60..], (uint)message.Length * 8);

        Span<uint> words = stackalloc uint[80];
        for (int i = 0; i < 16; i++)
            words[i] = BinaryPrimitives.ReadUInt32BigEndian(block[(4 * i)..]);
        for (int i = 16; i < words.Length; i++)
            words[i] = BitOperations.RotateLeft(words[i - 3] ^ words[i - 8] ^ words[i - 14] ^ words[i - 16], 1);

        const uint h0 = 0x67452301, h1 = 0xefcdab89, h2 = 0x98badcfe, h3 = 0x10325476, h4 = 0xc3d2e1f0;
        uint a = h0, b = h1, c = h2, d = h3, e = h4;
        for (int i = 0; i < 20; i++)
            Round(words[i], (b & c) | (~b & d), 0x5a827999);
        for (int i = 20; i < 40; i++)
            Round(words[i], b ^ c ^ d, 0x6ed9eba1);
        for (int i = 40; i < 60; i++)
            Round(words[i], (b & c) | (b & d) | (c & d), 0x8f1bbcdc);
        for (int i = 60; i < 80; i++)
            Round(words[i], b ^ c ^ d, 0xca62c1d6);

        BinaryPrimitives.WriteUInt32BigEndian(digest, unchecked(h0 + a));
        BinaryPrimitives.WriteUInt32BigEndian(digest[4..], unchecked(h1 + b));
        BinaryPrimitives.WriteUInt32BigEndian(digest[8..], unchecked(h2 + c));
        BinaryPrimitives.WriteUInt32BigEndian(digest[12..], unchecked(h3 + d));
        BinaryPrimitives.WriteUInt32BigEndian(digest[16..], unchecked(h4 + e));
        return 20;

        void Round(uint word, uint f, uint k)
        {
            uint next = unchecked(BitOperations.RotateLeft(a, 5) + f + e + word + k);
            e = d;
            d = c;
            c = BitOperations.RotateLeft(b, 30);
            b = a;
            a = next;
        }
    }
}
