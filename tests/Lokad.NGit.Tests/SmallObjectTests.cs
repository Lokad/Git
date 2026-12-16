using System.Security.Cryptography;
using System.Text;

namespace Lokad.NGit.Tests;

public sealed class SmallObjectTests
{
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
