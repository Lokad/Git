using System.IO.Compression;

namespace Lokad.NGit.Tests;

public sealed class FixedInflaterTests
{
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
            data[2] = (byte)((data[2] & 248) | 3);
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
