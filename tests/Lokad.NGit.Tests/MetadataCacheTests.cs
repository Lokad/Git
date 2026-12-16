using Lokad.NGit.Fixtures;

namespace Lokad.NGit.Tests;

public sealed class MetadataCacheTests
{
    [Fact]
    public void ChargesBySizeAndBoundsCountWithoutChargingDuplicates()
    {
        var cache = new MetadataCache<string>(4096);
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
