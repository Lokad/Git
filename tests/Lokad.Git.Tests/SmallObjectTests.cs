using System.Security.Cryptography;
using System.Text;

namespace Lokad.Git.Tests;

public sealed class SmallObjectTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(8191)]
    [InlineData(8192)]
    [InlineData(8193)]
    [InlineData(65537)]
    [InlineData(1048576)]
    public void ShortReadsStillCheckLengthAndPayloadAcrossBufferLimit(int size)
    {
        var bytes = new byte[size];
        new Random(3621).NextBytes(bytes);
        var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {size}\0"));
        var id = new ObjectId(SHA256.HashData((byte[])[.. header, .. bytes]));
        GitObject Read(byte[] data)
        {
            using var input = new ShortReads(data);
            return GitObject.ReadVerified(id, GitObjectKind.Blob, size, input, default);
        }
        using var result = Read(bytes);
        Assert.Equal(0, result.Content.Position);
        Assert.Equal(bytes, ((MemoryStream)result.Content).ToArray());
        Assert.Throws<InvalidDataException>(() => Read([.. bytes, 1]));
        if (size == 0) return;
        Assert.Throws<InvalidDataException>(() => Read(bytes[..^1]));
        bytes[^1] ^= 1;
        Assert.Throws<InvalidDataException>(() => Read(bytes));
    }

    private sealed class ShortReads(byte[] bytes) : MemoryStream(bytes)
    {
        public override int Read(Span<byte> buffer) => base.Read(buffer[..Math.Min(buffer.Length, 31)]);
    }

    [Fact]
    public void CommitBatchesMatchFrameworkAcrossPaddingBoundariesAndPartialBatches()
    {
        var random = new Random(4871);
        using var batch = new CommitBatch();
        var sizes = Enumerable.Range(0, 2305).ToArray();
        random.Shuffle(sizes);
        foreach (var size in sizes)
        {
            var bytes = new byte[size];
            random.NextBytes(bytes);
            batch.Add(CommitId(bytes), bytes);
            // The input is shared scratch in a walk.
            Array.Fill(bytes, (byte)0xff);
            if (size % 19 == 0) batch.Flush();
        }
        batch.Flush();
    }

    [Theory]
    [InlineData(46, 300, 109, 110, 45, 237, 238, 173, 172, 44, 236, 111, 47, 299, 174, 108)]
    [InlineData(301, 492, 364, 365, 428, 429, 302, 491, 363, 366, 427, 430, 350, 390, 410, 450)]
    [InlineData(493, 1003, 556, 557, 620, 621, 684, 685, 748, 749, 812, 813, 940, 941, 999, 1000)]
    [InlineData(1004, 2283, 1067, 1068, 1515, 1516, 1643, 1644, 1707, 1708, 1899, 1900, 2155, 2156, 2219, 2220)]
    public void CommitBatchChecksEveryLaneAndTheLastPartialBatch(params int[] lengths)
    {
        for (int count = 1; count <= 16; count++)
        for (int corrupt = 0; corrupt < count; corrupt++)
            Assert.Throws<InvalidDataException>(() => Check(count, corrupt));

        void Check(int count, int corrupt)
        {
            using var batch = new CommitBatch();
            for (int i = 0; i < count; i++)
            {
                var bytes = new byte[lengths[i]];
                var id = CommitId(bytes);
                if (i == corrupt) bytes[^1] ^= 1;
                batch.Add(id, bytes);
            }
            batch.Flush();
        }
    }

    [Fact]
    public void CommitBatchDetectsCorruptionInEveryWordOfEachLane()
    {
        var random = new Random(7531);
        var messages = new byte[16][];
        var ids = new ObjectId[16];
        for (int i = 0; i < messages.Length; i++)
        {
            messages[i] = new byte[200];
            random.NextBytes(messages[i]);
            ids[i] = CommitId(messages[i]);
        }

        // The second 64-byte block is entirely payload in every lane.
        int start = 64 - "commit 200\0"u8.Length;
        for (int lane = 0; lane < messages.Length; lane++)
        for (int word = 0; word < 16; word++)
        {
            int offset = start + word * 4 + lane % 4;
            messages[lane][offset] ^= 1;
            Assert.Throws<InvalidDataException>(Check);
            messages[lane][offset] ^= 1;
        }
        Check();

        void Check()
        {
            using var batch = new CommitBatch();
            for (int i = 0; i < messages.Length; i++) batch.Add(ids[i], messages[i]);
            batch.Flush();
        }
    }

    [Fact]
    public void ReusedCommitLanesClearTheLongestPadding()
    {
        using var batch = new CommitBatch();
        // Fill each group to capacity, then put the padding marker
        // at byte 55 or 56 of a block in each reused lane. At 56 the
        // length field needs another block, so stale bytes can change
        // the digest even beyond the block containing the payload.
        foreach (var (capacity, start) in new[] { (300, 45), (492, 364), (1003, 556), (2283, 1067) })
        {
            var dirty = new byte[capacity];
            Array.Fill(dirty, (byte)0xff);
            var id = CommitId(dirty);
            for (int i = 0; i < 16; i++) batch.Add(id, dirty);
            for (int i = 0; i < 16; i++)
            {
                var message = new byte[start + i % 2];
                batch.Add(CommitId(message), message);
            }
        }
        batch.Flush();
    }

    [Fact]
    public void PartialCommitBatchesIgnoreUnusedLanesFromEarlierCommits()
    {
        using var batch = new CommitBatch();
        int[] lengths = [300, 492, 1003, 2283];
        foreach (int count in new[] { 16, 11, 1 })
        {
            for (int i = 0; i < count; i++)
            foreach (int length in lengths)
            {
                var bytes = new byte[length - i];
                bytes[0] = (byte)count;
                batch.Add(CommitId(bytes), bytes);
            }
            batch.Flush();
        }
    }

    [Fact]
    public void CommitBatchChecksEveryBitOfTheExpectedDigest()
    {
        byte[] bytes = "commit contents"u8.ToArray();
        var digest = new byte[20];
        CommitId(bytes).CopyTo(digest);
        for (int bit = 0; bit < 160; bit++)
        {
            digest[bit / 8] ^= (byte)(1 << (bit % 8));
            var id = new ObjectId(digest);
            Assert.Throws<InvalidDataException>(() =>
            {
                using var batch = new CommitBatch();
                batch.Add(id, bytes);
                batch.Flush();
            });
            digest[bit / 8] ^= (byte)(1 << (bit % 8));
        }
    }

    private static ObjectId CommitId(byte[] bytes)
    {
        var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"commit {bytes.Length}\0"));
        return new ObjectId(SHA1.HashData((byte[])[.. header, .. bytes]));
    }

    [Fact]
    public void SingleBlockDigestMatchesFrameworkAtEveryLength()
    {
        var random = new Random(733);
        byte[] digest = new byte[20];
        for (int length = 0; length <= 55; length++)
        {
            var input = new byte[length];
            for (int i = 0; i < 32; i++)
            {
                random.NextBytes(input);
                Assert.Equal(20, SingleBlockSha1.Hash(input, digest));
                Assert.Equal(SHA1.HashData(input), digest);
            }
        }
        Assert.Throws<ArgumentOutOfRangeException>(() => SingleBlockSha1.Hash(new byte[56], digest));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void BufferedVerificationIncludesHeaderAndChecksTheFullDigest(bool sha256)
    {
        var random = new Random(147);
        for (int length = 0; length <= 64; length++)
        {
            var payload = new byte[length];
            random.NextBytes(payload);
            var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {length}\0"));
            byte[] raw = [.. header, .. payload];
            var digest = sha256 ? SHA256.HashData(raw) : SHA1.HashData(raw);
            using var obj = GitObject.VerifyBuffer(new ObjectId(digest), GitObjectKind.Blob, payload);
            Assert.Equal(payload, ((MemoryStream)obj.Content).ToArray());
            digest[^1] ^= 1;
            Assert.Throws<InvalidDataException>(() =>
                GitObject.VerifyBuffer(new ObjectId(digest), GitObjectKind.Blob, payload));
        }
    }
}
