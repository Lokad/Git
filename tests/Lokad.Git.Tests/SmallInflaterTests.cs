using System.IO.Compression;

namespace Lokad.Git.Tests;

public sealed class SmallInflaterTests
{
    [Fact]
    public void DynamicBlockMatchesZlibAndRejectsBrokenTablesLengthsAndChecksums()
    {
        // Pin a commit compressed with dynamic trees independently of the
        // platform's choice of compression strategy.
        var data = Convert.FromBase64String(
            "eJydjVsKwjAQRf+zivkXJMlMHgUR/XEFbiCPiS1YU2KELt9id+D9Olw4nN6YQRUMRhqnUIfBl0w5opRM1ppBKY5DjqR1JrGExq8ODqkEZZCSJRMTus3Q6It3NnmHPpJCOWgnwqePtcGd3x2uO5/278JrmJcnH2t7nEE5a+VvcJBbWqQ6z1Pv/I8rbtMKfWRovHDonDdItWXxBfD1Rs0=");
        Assert.Equal(5, data[2] & 7);
        var actual = new byte[236];
        Assert.True(SmallInflater.TryDecode(data, actual));
        Check(data);
        Assert.False(SmallInflater.TryDecode(data, new byte[235]));
        Assert.False(SmallInflater.TryDecode(data, new byte[237]));
        Assert.False(SmallInflater.TryDecode([.. data, 0], actual));
        Assert.False(SmallInflater.TryDecode([.. data, .. data], actual));
        Assert.True(SmallInflater.TryDecodePrefix([.. data, .. data], actual, out int used));
        Assert.Equal(data.Length, used);
        Check(data);
        var damaged = data.ToArray();
        damaged[^1] ^= 1;
        Assert.False(SmallInflater.TryDecodePrefix([.. damaged, .. data], actual, out _));
        for (int n = 0; n < data.Length; n++)
            Assert.False(SmallInflater.TryDecode(data.AsSpan(0, n), actual));
        for (int n = 0; n < data.Length * 8; n++)
        {
            data[n / 8] ^= (byte)(1 << (n % 8));
            if (SmallInflater.TryDecode(data, actual)) Check(data);
            data[n / 8] ^= (byte)(1 << (n % 8));
        }

        void Check(byte[] encoded)
        {
            using var zlib = new ZLibStream(new MemoryStream(encoded), CompressionMode.Decompress);
            var expected = new byte[actual.Length];
            zlib.ReadExactly(expected);
            Assert.Equal(-1, zlib.ReadByte());
            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void LiteralLengthsUseNarrowAndFullWidthCodeTables(bool wide, bool sparse)
    {
        // A final dynamic block with 257 literal/length codes, two
        // distance codes and 18 code lengths in RFC 1951 order.
        var data = new byte[128];
        data[0] = 0x78;
        data[1] = 1;
        int bit = 16;
        void Bits(int n, int count)
        {
            for (int i = 0; i < count; i++, bit++)
                data[bit >> 3] |= (byte)(((n >> i) & 1) << (bit & 7));
        }

        Bits(5, 3);
        Bits(0, 5);
        Bits(1, 5);
        Bits(14, 4);
        int[] widths = wide ? [1, 2, 3, 4, 5, 7, 6] : [2, 2, 0, 0, 0, 2, 0];
        int[] order = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1];
        foreach (int i in order)
            Bits(i < widths.Length ? widths[i] : i == 18 ? (wide ? 7 : 2) : 0, 3);

        // Give 31 literals and the end marker five-bit codes. The sparse
        // alphabet puts ties on both sides of every 64-symbol boundary.
        byte[] expected = sparse
            ? [0, 1, 2, 3, 4, 5, 6, 63, 64, 65, 66, 67, 68, 69, 70, 127,
               128, 129, 130, 131, 132, 133, 134, 191, 192, 193, 194, 195, 196, 197, 255]
            : Enumerable.Range(0, 31).Select(i => (byte)i).ToArray();
        // In wire order, the symbol for length 5 is 10 or 1111110.
        void Five() => Bits(wide ? 63 : 1, wide ? 7 : 2);
        int next = 0;
        foreach (int symbol in expected.Select(b => (int)b).Append(256))
        {
            while (next < symbol)
            {
                int count = Math.Min(symbol - next, 138);
                Assert.InRange(count, 11, 138);
                Bits(wide ? 127 : 3, wide ? 7 : 2);
                Bits(count - 11, 7);
                next += count;
            }
            Five();
            next++;
        }
        Bits(wide ? 1 : 2, 2);
        Bits(wide ? 1 : 2, 2);

        for (int value = 0; value <= 31; value++)
            for (int i = 4; i >= 0; i--) Bits(value >> i, 1);
        int size = (bit + 7) / 8;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(size), Checksum(expected));
        var input = data[..(size + 4)];

        using var zlib = new ZLibStream(new MemoryStream(input), CompressionMode.Decompress);
        var actual = new byte[expected.Length];
        zlib.ReadExactly(actual);
        Assert.Equal(-1, zlib.ReadByte());
        Assert.Equal(expected, actual);
        Array.Fill(actual, (byte)0xee);
        Assert.True(SmallInflater.TryDecode(input, actual));
        Assert.Equal(expected, actual);
        for (int n = 0; n < input.Length; n++)
            Assert.False(SmallInflater.TryDecode(input.AsSpan(0, n), actual));
    }

    [Fact]
    public void DynamicLengthRepeatCrossesFromLiteralsToDistances()
    {
        // The first nonzero literal length immediately follows the last
        // advertised header field. Its bits must not extend the alphabet.
        int[] order = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1, 15];
        for (int fields = 12; fields <= 19; fields++)
        foreach (int distances in new[] { 16, 30 })
        {
            byte[] data = new byte[64];
            data[0] = 0x78;
            data[1] = 1;
            int bit = 16;
            void Bits(int value, int count)
            {
                for (int i = 0; i < count; i++, bit++)
                    data[bit >> 3] |= (byte)(((value >> i) & 1) << (bit & 7));
            }

            Bits(5, 3);
            Bits(1, 5); // 258 literal and length symbols
            Bits(distances - 1, 5);
            Bits(fields - 4, 4);
            for (int i = 0; i < fields; i++)
                Bits(order[i] is 0 or 4 or 16 or 18 ? 2 : 0, 3);

            // Four-bit codes for literals 0..11 and 254..257. Repeat
            // the length of 254 six times, covering distances 0..2.
            void Four() => Bits(2, 2);
            void RepeatSix() { Bits(1, 2); Bits(3, 2); }
            void Zeros(int count) { Bits(3, 2); Bits(count - 11, 7); }
            for (int i = 0; i < 12; i++) Four();
            Zeros(138);
            Zeros(104);
            Four();
            RepeatSix();
            if (distances == 30) Zeros(14);
            Four();
            RepeatSix();
            RepeatSix();

            // Three literals, a length-three match at distance one and end.
            foreach (int code in new[] { 0, 8, 4, 15, 0, 7 }) Bits(code, 4);
            byte[] expected = [0, 1, 2, 2, 2, 2];
            int end = (bit + 7) / 8;
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(end), Checksum(expected));
            var input = data[..(end + 4)];
            using var zlib = new ZLibStream(new MemoryStream(input), CompressionMode.Decompress);
            byte[] actual = new byte[expected.Length];
            zlib.ReadExactly(actual);
            Assert.Equal(-1, zlib.ReadByte());
            Assert.Equal(expected, actual);
            Array.Fill(actual, (byte)0xee);
            Assert.True(SmallInflater.TryDecode(input, actual));
            Assert.Equal(expected, actual);
            for (int n = 0; n < input.Length; n++)
                Assert.False(SmallInflater.TryDecode(input.AsSpan(0, n), actual));

            // An extra code in the last field overfills the tree.
            if (fields == 19)
            {
                int last = 33 + 3 * (fields - 1);
                input[last / 8] |= (byte)(1 << (last % 8));
                Assert.False(SmallInflater.TryDecode(input, actual));
            }
        }
    }

    [Theory]
    [InlineData(8, 4, 257, true)]
    [InlineData(9, 5, 257, true)]
    [InlineData(10, 6, 257, true)]
    [InlineData(11, 6, 257, false)]
    [InlineData(10, 7, 257, false)]
    [InlineData(8, 4, 285, true)]
    [InlineData(9, 5, 285, true)]
    [InlineData(10, 6, 285, true)]
    [InlineData(11, 6, 285, false)]
    [InlineData(10, 7, 285, false)]
    public void DynamicBlocksUseTheLongestLiteralAndDistanceCodes(int width, int depth, int match, bool supported)
    {
        var data = new byte[1024];
        data[0] = 0x78;
        data[1] = 1;
        int bit = 16;
        void Bits(int n, int count)
        {
            for (int i = 0; i < count; i++, bit++)
                data[bit >> 3] |= (byte)(((n >> i) & 1) << (bit & 7));
        }

        // The last literal/length symbol is either 257 (length 3)
        // or 285 (length 258). The alphabet for lengths 0..14
        // and repeat symbol 18 consists of sixteen four-bit codes.
        Bits(5, 3);
        Bits(match - 256, 5);
        Bits(depth, 5);
        Bits(14, 4);
        int[] order = [16, 17, 18, 0, 8, 7, 9, 6, 10, 5, 11, 4, 12, 3, 13, 2, 14, 1];
        foreach (int i in order) Bits(i is 16 or 17 ? 0 : 4, 3);
        void Length(int value)
        {
            for (int i = 3; i >= 0; i--) Bits(value >> i, 1);
        }

        // Each tree has one code at each shorter length and two
        // codes at its maximum length, ending in 0 and 1 respectively.
        for (int i = 1; i < width; i++) Length(i);
        int unused = bit;
        Length(0);
        foreach (int count in new[] { 138, 256 - width - 138 })
        {
            Bits(15, 4);
            Bits(count - 11, 7);
        }
        Length(width); // end
        if (match == 285)
        {
            Bits(15, 4); // 27 unused codes, 257..283
            Bits(27 - 11, 7);
            unused = bit;
            Length(0); // 284
        }
        Length(width); // match
        for (int i = 1; i <= depth; i++) Length(i);
        Length(depth);

        var expected = new byte[1000 + (match == 285 ? 258 : 3)];
        for (int i = 0; i < 1000; i++)
        {
            int value = i % (width - 1);
            expected[i] = (byte)value;
            Bits((1 << value) - 1, value + 1);
        }
        Bits((1 << width) - 1, width);
        Bits((1 << depth) - 1, depth);
        Bits(0, depth / 2 - 1);
        int distance = depth switch { 4 => 5, 5 => 7, 6 => 9, _ => 13 };
        for (int i = 1000; i < expected.Length; i++) expected[i] = expected[i - distance];
        Bits((1 << (width - 1)) - 1, width);
        int size = (bit + 7) / 8;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(data.AsSpan(size), Checksum(expected));
        var input = data[..(size + 4)];

        using var zlib = new ZLibStream(new MemoryStream(input), CompressionMode.Decompress);
        var actual = new byte[expected.Length];
        zlib.ReadExactly(actual);
        Assert.Equal(-1, zlib.ReadByte());
        Assert.Equal(expected, actual);
        Array.Fill(actual, (byte)0xee);
        Assert.Equal(supported, SmallInflater.TryDecode(input, actual));
        if (supported) Assert.Equal(expected, actual);
        Assert.False(SmallInflater.TryDecode([.. input, 0], actual));
        Assert.False(SmallInflater.TryDecode(input.AsSpan(0, input.Length - 1), actual));
        // Adding a code to a complete tree overfills it, even when its
        // length exceeds the lookup width and the stream never uses it.
        foreach (int extra in new[] { 1, width, 14 })
        {
            data = input.ToArray();
            bit = unused;
            Length(extra);
            Assert.False(SmallInflater.TryDecode(data, actual));
        }
        input[^1] ^= 1;
        Assert.False(SmallInflater.TryDecode(input, actual));
    }

    [Fact]
    public void SmallDynamicBlocksDecodeRandomLiteralRunsAndOverlappingMatches()
    {
        var random = new Random(53136);
        for (int i = 0; i < 1000; i++)
        {
            int alphabet = random.Next(2, 128);
            int period = random.Next(20, 400);
            byte[] expected = new byte[random.Next(period, 2048)];
            for (int j = 0; j < period; j++) expected[j] = (byte)random.Next(alphabet);
            for (int j = period; j < expected.Length; j++) expected[j] = expected[j - period];
            using var buffer = new MemoryStream();
            using (var stream = new ZLibStream(buffer, CompressionLevel.Optimal, leaveOpen: true))
                stream.Write(expected);
            var input = buffer.ToArray();
            if ((input[2] & 7) != 5) continue;
            var actual = new byte[expected.Length + 2];
            actual.AsSpan().Fill(0xcc);
            if (SmallInflater.TryDecode(input, actual.AsSpan(1, expected.Length)))
                Assert.Equal(expected, actual[1..^1]);
            Assert.Equal(0xcc, actual[0]);
            Assert.Equal(0xcc, actual[^1]);
        }
    }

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
            Assert.True(SmallInflater.TryDecode(input, actual));
            Assert.Equal(expected, actual);
            Assert.True(SmallInflater.TryDecodePrefix([.. input, .. input], actual, out int used));
            Assert.Equal(input.Length, used);
            Assert.Equal(expected, actual);
            Assert.False(SmallInflater.TryDecode(Encode(start + empty + "010" + copy), actual));
            Assert.False(SmallInflater.TryDecode(Encode(start + empty + "111" + copy), actual));
            Assert.False(SmallInflater.TryDecode(Encode(start + empty + "101" + copy), actual));
            Assert.False(SmallInflater.TryDecode(Encode(start + empty + "100" + copy), actual));
            Assert.False(SmallInflater.TryDecode(Encode(start + "110" + copy + empty), actual));
            input[^1] ^= 1;
            Assert.False(SmallInflater.TryDecode(input, actual));
            Assert.False(SmallInflater.TryDecodePrefix([.. input, 0, 0, 0, 0], actual, out _));
        }
    }

    [Fact]
    public void LongFixedBlocksDecodeMixedLiteralsAndRejectBadTrailers()
    {
        var random = new Random(32201);
        foreach (int size in new[] { 1023, 1024, 1025, 2048, 4096, 14336 })
        {
            for (int run = 0; run < 8; run++)
            {
                byte[] expected = new byte[size];
                random.NextBytes(expected);
                // Emit a fixed block explicitly. Even with the fixed
                // strategy, zlib can store incompressible data verbatim.
                byte[] encoded = new byte[size * 2];
                encoded[0] = 0x78;
                encoded[1] = 1;
                encoded[2] = 3;
                int bit = 19;
                void Emit(int code, int length)
                {
                    for (int i = length - 1; i >= 0; i--, bit++)
                        encoded[bit / 8] |= (byte)(((code >> i) & 1) << (bit % 8));
                }
                for (int i = 0; i < size;)
                {
                    if (i == 450 + run)
                    {
                        Emit(1, 7); // Length three.
                        Emit(0, 5); // Distance one.
                        expected.AsSpan(i, 3).Fill(expected[i - 1]);
                        i += 3;
                        continue;
                    }
                    int symbol = expected[i++];
                    if (symbol < 144) Emit(48 + symbol, 8);
                    else Emit(400 + symbol - 144, 9);
                }
                Emit(0, 7);
                var stream = encoded[..((bit + 7) / 8 + 4)];
                System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(stream.AsSpan(^4), Checksum(expected));
                Assert.True(stream.Length > size);
                using (var oracle = new ZLibStream(new MemoryStream(stream), CompressionMode.Decompress))
                {
                    byte[] verified = new byte[size];
                    oracle.ReadExactly(verified);
                    Assert.Equal(-1, oracle.ReadByte());
                    Assert.Equal(expected, verified);
                }
                byte[] result = new byte[size + 8];
                result.AsSpan().Fill(0xcc);
                Assert.True(SmallInflater.TryDecode(stream, result.AsSpan(4, size)));
                Assert.Equal(expected, result[4..^4]);
                Assert.True(SmallInflater.TryDecodePrefix([.. stream, 1, 2, 3], result.AsSpan(4, size), out int used));
                Assert.Equal(stream.Length, used);
                Assert.False(SmallInflater.TryDecode(stream, result.AsSpan(4, size - 1)));
                Assert.False(SmallInflater.TryDecode(stream.AsSpan(0, stream.Length - 1), result.AsSpan(4, size)));
                stream[^2] ^= 1;
                Assert.False(SmallInflater.TryDecode(stream, result.AsSpan(4, size)));
                Assert.False(result.AsSpan(0, 4).ContainsAnyExcept((byte)0xcc));
                Assert.False(result.AsSpan(^4).ContainsAnyExcept((byte)0xcc));
            }
        }
    }

    [Fact]
    public void LiteralRunsAtEveryBitOffsetStopAtNineBitCodesAndBlockEnds()
    {
        // Emit one fixed block directly. A nine-bit literal changes the
        // alignment of every subsequent eight-bit literal by one bit.
        // Stop the run at each lane, including the last partial group
        // after several full vectors. The block end uses seven zero bits.
        for (int prefix = 0; prefix < 8; prefix++)
        foreach (int tail in new[] { 0, 3, 67 })
        foreach (int count in Enumerable.Range(0, 130).Concat([1023, 1024, 1025, 2048]))
        {
            byte[] suffix = tail == 0 ? [] : [144, 143, 0, .. Enumerable.Repeat((byte)42, tail - 3)];
            byte[] expected = [.. Enumerable.Repeat((byte)255, prefix),
                .. Enumerable.Range(0, count).Select(i => (byte)(i * 13 % 144)), .. suffix];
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
            Assert.True(SmallInflater.TryDecode(input.AsSpan(0, end + 4), actual.AsSpan(1, expected.Length)));
            Assert.Equal(expected, actual[1..^1]);
            Assert.Equal(0xcc, actual[0]);
            Assert.Equal(0xcc, actual[^1]);
            if (tail != 0 || count < 16) continue;

            var encoded = input.AsSpan(0, end + 4);
            actual[^2] = 0xcc;
            Assert.False(SmallInflater.TryDecode(encoded, actual.AsSpan(1, expected.Length - 1)));
            Assert.Equal(0xcc, actual[^2]);
            Assert.False(SmallInflater.TryDecode(encoded, actual.AsSpan(1)));
            // Remove the byte containing the last bit of the end marker
            // but preserve the correct Adler-32 for the entire output.
            input.AsSpan(end, 4).CopyTo(input.AsSpan(end - 1));
            Assert.False(SmallInflater.TryDecode(input.AsSpan(0, end + 3), actual.AsSpan(1, expected.Length)));
        }
    }

    [Fact]
    public void AdlerCountsEachByteOnceForEveryInitialGroupSize()
    {
        var buffer = new byte[5552 + 160];
        new Random(731204).NextBytes(buffer);
        for (int prefix = 1; prefix <= 32; prefix++)
        {
            // End each span at the same byte. The final checksum chunk
            // starts with an overlap of 32 - prefix bytes.
            foreach (int length in new[] { 32 + prefix, 64 + prefix, 5552 + 64 + prefix })
            {
                var data = buffer.AsSpan(buffer.Length - length);
                uint expected = Checksum(data);
                Assert.Equal(expected, SmallInflater.Adler32(data));
                uint seed = SmallInflater.Adler32(data[..prefix]);
                Assert.Equal(expected, SmallInflater.Adler32(data[prefix..], seed));
            }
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
            Assert.Equal(Checksum(data), SmallInflater.Adler32(data));
            new Random(size).NextBytes(data);
            int split = size / 3;
            Assert.Equal(Checksum(data), SmallInflater.Adler32(data[split..], SmallInflater.Adler32(data[..split])));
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
            if (!SmallInflater.CanDecode(compressed)) continue;
            var actual = new byte[size];
            Assert.True(SmallInflater.TryDecode(compressed, actual));
            Assert.Equal(bytes, actual);
            Assert.False(SmallInflater.TryDecode(compressed, new byte[size + 1]));
            if (size > 0) Assert.False(SmallInflater.TryDecode(compressed, new byte[size - 1]));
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
        Assert.True(SmallInflater.TryDecode(data, actual));
        for (int size = 0; size < data.Length; size++)
            Assert.False(SmallInflater.TryDecode(data.AsSpan(0, size), actual));
        Assert.False(SmallInflater.TryDecode([.. data, 0], actual));
        Assert.False(SmallInflater.TryDecode([.. data, .. data], actual));
        for (int i = 0; i < data.Length; i++)
        for (int bit = 0; bit < 8; bit++)
        {
            data[i] ^= (byte)(1 << bit);
            // RFC 1951 permits the unused padding bits before the trailer to vary.
            if (SmallInflater.TryDecode(data, actual))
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
            data[2] = (byte)(i % 2 == 0 ? (data[2] & 249) | 2 : (data[2] & 248) | 5);
            // A zero trailer cannot be the Adler-32 of at most 257 bytes.
            data.AsSpan(^4).Clear();
            Assert.False(SmallInflater.TryDecode(data, buffer.AsSpan(0, random.Next(buffer.Length))));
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
