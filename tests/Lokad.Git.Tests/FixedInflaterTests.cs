using System.IO.Compression;

namespace Lokad.Git.Tests;

public sealed class FixedInflaterTests
{
    [Fact]
    public void FixedBlocksShareHistoryAtEveryBitAlignment()
    {
        for (int prefix = 0; prefix < 8; prefix++)
        {
            // Write the bits in transmission order. A nine-bit literal
            // shifts the next header by one. The final length/distance
            // pair reaches across an empty block and overlaps its copy.
            byte[] expected = [.. Enumerable.Repeat((byte)255, prefix), .. "ABABABAB"u8];
            string start = "010" + new string('1', 9 * prefix) + "01110001" + "01110010" + "0000000";
            string empty = "010" + "0000000";
            string copy = "0000100" + "00001" + "0000000"; // length 6, distance 2, end
            byte[] Encode(string bits)
            {
                var data = new byte[2 + (bits.Length + 7) / 8 + 4];
                data[0] = 0x78;
                data[1] = 1;
                for (int i = 0; i < bits.Length; i++)
                    data[2 + i / 8] |= (byte)((bits[i] - '0') << (i % 8));
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(^4), Checksum(expected));
                return data;
            }

            var input = Encode(start + empty + "110" + copy);
            var actual = new byte[expected.Length];
            using (var stream = new ZLibStream(new MemoryStream(input), CompressionMode.Decompress))
            {
                stream.ReadExactly(actual);
                Assert.Equal(-1, stream.ReadByte());
            }
            Assert.Equal(expected, actual);
            actual.AsSpan().Clear();
            Assert.True(FixedInflater.TryDecode(input, actual));
            Assert.Equal(expected, actual);
            Assert.False(FixedInflater.TryDecode(Encode(start + empty + "010" + copy), actual));
            Assert.False(FixedInflater.TryDecode(Encode(start + empty + "111" + copy), actual));
            Assert.False(FixedInflater.TryDecode(Encode(start + empty + "101" + copy), actual));
            Assert.False(FixedInflater.TryDecode(Encode(start + empty + "100" + copy), actual));
            Assert.False(FixedInflater.TryDecode(Encode(start + "110" + copy + empty), actual));
            input[^1] ^= 1;
            Assert.False(FixedInflater.TryDecode(input, actual));
        }
    }

    [Fact]
    public void LiteralRunsMayStartAtEveryBitOffsetAndEndWithANineBitCode()
    {
        // Emit one fixed block directly. A nine-bit literal changes the
        // alignment of every subsequent eight-bit literal by one bit.
        for (int prefix = 0; prefix < 8; prefix++)
        for (int count = 14; count <= 34; count++)
        {
            byte[] expected = [.. Enumerable.Repeat((byte)255, prefix),
                .. Enumerable.Range(0, count).Select(i => (byte)(i * 13 % 144)), 144, 143, 0];
            byte[] input = new byte[expected.Length * 2 + 8];
            input[0] = 0x78;
            input[1] = 1;
            input[2] = 3;
            int bit = 19;
            foreach (byte value in expected)
            {
                int code = value < 144 ? 48 + value : 400 + value - 144;
                for (int shift = value < 144 ? 7 : 8; shift >= 0; shift--, bit++)
                    input[bit / 8] |= (byte)(((code >> shift) & 1) << (bit % 8));
            }
            int end = (bit + 7 + 7) / 8; // Seven zero bits terminate the block.
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(input.AsSpan(end), Checksum(expected));
            var actual = new byte[expected.Length + 2];
            actual.AsSpan().Fill(0xcc);
            Assert.True(FixedInflater.TryDecode(input.AsSpan(0, end + 4), actual.AsSpan(1, expected.Length)));
            Assert.Equal(expected, actual[1..^1]);
            Assert.Equal(0xcc, actual[0]);
            Assert.Equal(0xcc, actual[^1]);
        }
    }

    [Fact]
    public void AdlerHandlesMaximumSumsPartialGroupsAndIncrementalUpdates()
    {
        byte[] bytes = new byte[3 * 5552 + 31];
        foreach (int size in new[] { 0, 15, 16, 31, 32, 33, 47, 48, 5551, 5552, 5553, bytes.Length })
        {
            var data = bytes.AsSpan(0, size);
            data.Fill(255);
            Assert.Equal(Checksum(data), FixedInflater.Adler32(data));
            new Random(size).NextBytes(data);
            int split = size / 3;
            Assert.Equal(Checksum(data), FixedInflater.Adler32(data[split..], FixedInflater.Adler32(data[..split])));
        }
    }

    private static uint Checksum(ReadOnlySpan<byte> data)
    {
        uint a = 1, b = 0;
        foreach (byte value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        return (b << 16) | a;
    }

    [Fact]
    public void DecodesLiteralRunsAndOverlappingCopiesLikeZlib()
    {
        // The fixed strategy keeps this differential check independent of
        // changes to the platform compressor's block selection heuristics.
        var random = new Random(743);
        int matched = 0;
        foreach (var size in new[] { 0, 1, 2, 8, 17, 127, 256, 511, 4096, 5553, 8192, 32000 })
        foreach (var period in new[] { 1, 2, 3, 5, 17, 33, 263, 1031, 4101, 9703 })
        {
            var bytes = new byte[size];
            random.NextBytes(bytes);
            for (int i = period; i < bytes.Length; i++) bytes[i] = bytes[i - period];
            var compressed = Compress(bytes);
            if (!FixedInflater.CanDecode(compressed)) continue;
            var actual = new byte[size];
            Assert.True(FixedInflater.TryDecode(compressed, actual));
            Assert.Equal(bytes, actual);
            Assert.False(FixedInflater.TryDecode(compressed, new byte[size + 1]));
            if (size > 0) Assert.False(FixedInflater.TryDecode(compressed, new byte[size - 1]));
            matched++;
        }
        Assert.True(matched > 50);
    }

    [Fact]
    public void RejectsTrailingTruncatedAndDamagedInputs()
    {
        var bytes = "a Git tree with a Git tree and a Git tree"u8.ToArray();
        var data = Compress(bytes);
        var actual = new byte[bytes.Length];
        Assert.True(FixedInflater.TryDecode(data, actual));
        for (int size = 0; size < data.Length; size++)
            Assert.False(FixedInflater.TryDecode(data.AsSpan(0, size), actual));
        Assert.False(FixedInflater.TryDecode([.. data, 0], actual));
        Assert.False(FixedInflater.TryDecode([.. data, .. data], actual));
        for (int i = 0; i < data.Length; i++)
        for (int bit = 0; bit < 8; bit++)
        {
            data[i] ^= (byte)(1 << bit);
            // RFC 1951 permits the unused padding bits before the trailer to vary.
            if (FixedInflater.TryDecode(data, actual))
            {
                Assert.Equal(data.Length - 5, i);
                Assert.Equal(bytes, actual);
            }
            data[i] ^= (byte)(1 << bit);
        }
    }

    [Fact]
    public void MalformedLengthsAndOffsetsStayWithinTheDeclaredBuffers()
    {
        var random = new Random(100);
        byte[] buffer = new byte[257];
        for (int i = 0; i < 2000; i++)
        {
            byte[] data = new byte[random.Next(8, 64)];
            random.NextBytes(data);
            data[0] = 0x78;
            data[1] = 0x01;
            data[2] = (byte)((data[2] & 249) | 2);
            // A zero trailer cannot be the Adler-32 of at most 257 bytes.
            data.AsSpan(^4).Clear();
            Assert.False(FixedInflater.TryDecode(data, buffer.AsSpan(0, random.Next(buffer.Length))));
        }
    }

    private static byte[] Compress(byte[] bytes)
    {
        using var output = new MemoryStream();
        var options = new ZLibCompressionOptions { CompressionStrategy = ZLibCompressionStrategy.Fixed };
        using (var stream = new ZLibStream(output, options, leaveOpen: true))
            stream.Write(bytes);
        return output.ToArray();
    }
}
