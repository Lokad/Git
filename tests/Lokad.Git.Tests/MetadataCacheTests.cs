using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class MetadataCacheTests
{
    [Fact]
    public void ReusedComparisonsSurviveUnrelatedReportsWithinTheByteBudget()
    {
        var cache = new TreeComparisonCache();
        var trees = Enumerable.Range(1, 66).Select(i => ObjectId.Parse(i.ToString("x40"))).ToArray();
        foreach (var tree in trees.Skip(1).Take(64))
            cache.Remember((trees[0], tree), [], 16 * 1024);

        Assert.NotNull(cache.Find((trees[0], trees[1])));
        cache.Remember((trees[0], trees[^1]), [], 16 * 1024);
        Assert.Null(cache.Find((trees[0], trees[2])));
        Assert.NotNull(cache.Find((trees[0], trees[1])));
        Assert.Null(cache.Find((trees[1], trees[0])));
        cache.Clear();
        Assert.Null(cache.Find((trees[0], trees[1])));
    }

    [Fact]
    public void ChargesBySizeAndBoundsCountWithoutChargingDuplicates()
    {
        var cache = new MetadataCache<ObjectId, string>(4096);
        var keys = Enumerable.Range(1, 10).Select(n => ObjectId.Parse(n.ToString("x40"))).ToArray();
        foreach (var id in keys.Take(8))
        {
            cache.Remember(id, "small", 1);
            cache.Remember(id, "duplicate", 1);
        }
        cache.Remember(keys[8], "oversized", 1025);
        Assert.Null(cache.Find(keys[8]));
        Assert.All(keys.Take(8), id => Assert.Equal("small", cache.Find(id)));
        cache.Remember(keys[9], "large", 1024);
        Assert.Null(cache.Find(keys[0]));
        Assert.Null(cache.Find(keys[1]));
        Assert.All(keys.Skip(2).Take(6), id => Assert.Equal("small", cache.Find(id)));
        Assert.Equal("large", cache.Find(keys[9]));
    }

    [Fact]
    public void DigestBucketsDoNotConfuseDifferentObjects()
    {
        var comparer = ObjectId.DigestComparer.Instance;
        var cache = new MetadataCache<ObjectId, string>(4096, comparer);
        var a = ObjectId.Parse("1111111111111111000000000000000000000000");
        var b = ObjectId.Parse("1111111111111111000000000000000100000000");
        Assert.Equal(comparer.GetHashCode(a), comparer.GetHashCode(b));
        cache.Remember(a, "first", 10);
        cache.Remember(b, "second", 10);
        Assert.Equal("first", cache.Find(a));
        Assert.Equal("second", cache.Find(b));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CachedPathsCheckBothRootAndRawPathAndObserveCancellation(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: true);
        var reader = Repository.Open(fixture.DirectoryPath);
        var tip = ObjectId.Parse(fixture.TipId);
        var tagged = ObjectId.Parse(fixture.TaggedCommitId);
        var path = new GitPath(ReaderFixture.FilePath);
        for (int i = 0; i < 2; i++)
        {
            Assert.Equal(fixture.BlobId, reader.FindEntry(tip, path)!.Value.Id.ToString());
            Assert.Equal(fixture.TaggedBlobId, reader.FindEntry(tagged, path)!.Value.Id.ToString());
            Assert.Equal(GitFileMode.Directory, reader.FindEntry(tip, new GitPath("docs"))!.Value.Mode);
            Assert.Null(reader.FindEntry(tip, new GitPath("docs/READ ME.txt")));
        }
        Assert.Throws<OperationCanceledException>(() => reader.FindEntry(tip, path, new CancellationToken(true)));
        var uncached = ObjectId.Parse(fixture.FirstCommitId);
        Assert.Throws<OperationCanceledException>(() => reader.FindEntry(uncached, path, new CancellationToken(true)));
        Assert.Null(reader.FindEntry(uncached, path));
    }

    [Fact]
    public void MetadataSurvivesPruningWhileRawReadsCheckStorageAndRefsKeepMoving()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = repo.ResolveCommit("main");
        var commit = repo.ReadCommit(tip);
        var tree = repo.ReadTree(commit.TreeId);
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs/heads/main"), fixture.TaggedCommitId);
        foreach (var id in new[] { fixture.TipId, fixture.TipTreeId })
            File.Delete(Path.Combine(fixture.DirectoryPath, "objects", id[..2], id[2..]));
        Assert.Equal(fixture.TaggedCommitId, repo.ResolveCommit("main").ToString());
        Assert.Equal(commit.Subject, repo.ReadCommit(tip).Subject);
        Assert.Equal(tree, repo.ReadTree(commit.TreeId));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(tip));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(commit.TreeId));
        var cancelled = new CancellationToken(true);
        Assert.Throws<OperationCanceledException>(() => repo.ReadCommit(tip, cancelled));
        Assert.Throws<OperationCanceledException>(() => repo.ReadTree(commit.TreeId, cancelled));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadCommitCanConsumeTheLastVerifiedPeelAfterPruning(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: false);
        var reader = Repository.Open(fixture.DirectoryPath);
        var release = reader.ResolveCommit("v1");
        var hex = fixture.TaggedCommitId;
        File.Delete(Path.Combine(fixture.DirectoryPath, "objects", hex[..2], hex[2..]));
        Assert.Equal(release, reader.ResolveCommit("v1"));
        Assert.Equal(release, reader.ResolveCommit("refs/tags/v1"));
        Assert.Throws<OperationCanceledException>(() => reader.ResolveCommit("v1", new CancellationToken(true)));
        Assert.Throws<OperationCanceledException>(() => reader.ReadCommit(release, new CancellationToken(true)));
        Assert.Throws<GitObjectNotFoundException>(() => reader.ReadObject(release));
        Assert.Equal("Add documentation", reader.ReadCommit(release).Subject);
        Assert.Equal(fixture.TipId, reader.ReadCommit(ObjectId.Parse(fixture.TipId)).Id.ToString());
    }

    [Fact]
    public void PeelReusesVerifiedMetadataButResolvesTheTagNameAgain()
    {
        using var fixture = new ReaderFixture(false, packed: false);
        var reader = Repository.Open(fixture.DirectoryPath);
        var release = reader.ReadCommit(reader.ResolveCommit("v1"));
        foreach (var id in new[] { fixture.TagId, fixture.TaggedCommitId })
            File.Delete(Path.Combine(fixture.DirectoryPath, "objects", id[..2], id[2..]));
        Assert.Equal(release.Id, reader.ResolveCommit("v1"));
        Assert.Equal(release.TreeId, reader.Resolve("v1^{tree}"));
        var tag = ObjectId.Parse(fixture.TagId);
        Assert.Equal(release.Id, reader.ReadTag(tag).TargetId);
        Assert.Throws<GitObjectNotFoundException>(() => reader.ReadObject(tag));
        Assert.Throws<OperationCanceledException>(() => reader.ReadTag(tag, new CancellationToken(true)));
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs", "tags", "v1"), fixture.TipId);
        Assert.Equal(fixture.TipId, reader.ResolveCommit("v1").ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SmallBlobsHavePrivateStreamsAndRawReadsStillCheckStorage(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: false);
        var reader = Repository.Open(fixture.DirectoryPath);
        var id = ObjectId.Parse(fixture.BlobId);
        using var first = reader.OpenBlob(id);
        first.WriteByte(0);
        File.Delete(Path.Combine(fixture.DirectoryPath, "objects", fixture.BlobId[..2], fixture.BlobId[2..]));
        using var second = reader.OpenBlob(id);
        Assert.Equal('D', second.ReadByte());
        second.WriteByte(0);
        using var third = reader.OpenBlob(id);
        using var data = new MemoryStream();
        third.CopyTo(data);
        Assert.Equal(ReaderFixture.FileContent, data.ToArray());
        Assert.Throws<GitObjectNotFoundException>(() => reader.ReadObject(id));
        Assert.Throws<OperationCanceledException>(() => reader.OpenBlob(id, new CancellationToken(true)));
    }

    [Fact]
    public void LargerBlobsAreNotRetained()
    {
        using var fixture = new ReaderFixture(false, packed: false);
        var reader = Repository.Open(fixture.DirectoryPath);
        var hex = fixture.WriteLoose("blob", new byte[65537]);
        var id = ObjectId.Parse(hex);
        using var first = reader.OpenBlob(id);
        File.Delete(Path.Combine(fixture.DirectoryPath, "objects", hex[..2], hex[2..]));
        Assert.Throws<GitObjectNotFoundException>(() => reader.OpenBlob(id));
    }

    [Fact]
    public async Task CachedTreesHaveIndependentCursors()
    {
        using var fixture = new ReaderFixture(true, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = repo.ResolveCommit("main");
        var release = repo.ResolveCommit("v1");
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
        {
            for (int i = 0; i < 10; i++)
            {
                Assert.Equal(4, repo.Compare(release, tip).Count());
                Assert.Equal(5, repo.EnumerateFiles(tip).Count());
            }
        })));
    }
}
