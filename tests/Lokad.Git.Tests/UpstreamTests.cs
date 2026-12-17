using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class UpstreamTests
{
    private const string Config = """
        [remote "origin"]
            fetch = refs/heads/x:refs/heads/no
            fetch = +refs/heads/releases/*-end:refs/cache/r-*/tip
            fetch = +refs/heads/*:refs/remotes/origin/*
            fetch = ^refs/heads/releases/*
        [branch "main"]
            remote = other
            remote = origin
            merge = refs/heads/releases/v1/a-end
            merge = refs/heads/x
        [branch "local"]
            remote = .
            merge = refs/heads/main
        [branch "another"]
            remote = origin
            merge = refs/heads/x
        [branch "unmapped"]
            remote = origin
            merge = refs/test/y
        """;
    private const string Tracking = "refs/cache/r-v1/a/tip";

    private static void Configure(ReaderFixture fixture)
    {
        var dir = fixture.DirectoryPath;
        File.AppendAllText(Path.Combine(dir, "config"), Config);
        Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(dir, Tracking))!);
        File.WriteAllText(Path.Combine(dir, Tracking), fixture.TaggedCommitId + "\n");
        foreach (var name in new[] { "local", "another", "no", "unmapped" })
            File.WriteAllText(Path.Combine(dir, "refs/heads", name), fixture.FirstCommitId + "\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LiveUpstreamIdsRespectTheFirstMergeAndFirstPositiveMapping(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        Configure(fixture);
        var repo = Repository.Open(fixture.DirectoryPath);
        var release = ObjectId.Parse(fixture.TaggedCommitId);
        var expected = new GitUpstream("main", "origin", "refs/heads/releases/v1/a-end", Tracking, release);
        Assert.Equal(expected, repo.FindUpstream());
        Assert.Equal(expected, repo.FindUpstream("main"));
        Assert.Equal(release, repo.Resolve("@{upstream}"));
        Assert.Equal(fixture.FirstCommitId, repo.ResolveCommit("main@{u}~1").ToString());
        var pair = repo.ReadCommitPair("HEAD@{u}", "local@{upstream}^0");
        Assert.Equal(release, pair.From.Id);
        Assert.Equal(fixture.TipId, pair.To.Id.ToString());
        Assert.Equal(pair, repo.ReadCommitPair("@{upstream}", "HEAD"));
        Assert.Equal(pair, repo.ReadCommitPair("@{u}", "@"));
        Assert.Equal("refs/heads/no", repo.FindUpstream("another")!.TrackingRef);

        var path = Path.Combine(fixture.DirectoryPath, Tracking);
        File.Delete(path);
        Assert.Equal(expected with { Id = null }, repo.FindUpstream());
        Assert.Throws<KeyNotFoundException>(() => repo.Resolve("main@{upstream}"));
        File.WriteAllText(path, fixture.FirstCommitId + "\n");
        Assert.Equal(fixture.FirstCommitId, repo.FindUpstream()!.Id.ToString());
        Assert.Equal(fixture.FirstCommitId, repo.Resolve("@{u}").ToString());
    }

    [Fact]
    public void FollowsSymbolicHeadChainsAndRejectsBrokenHeadValues()
    {
        using var fixture = new ReaderFixture(false, false);
        Configure(fixture);
        var repo = Repository.Open(fixture.DirectoryPath);
        var head = Path.Combine(fixture.DirectoryPath, "HEAD");
        File.WriteAllText(head, "ref: refs/heads/link\n");
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs/heads/link"), "ref: refs/heads/main\n");
        Assert.Equal("main", repo.FindUpstream()!.Branch);
        Assert.Equal(fixture.TaggedCommitId, repo.Resolve("@{upstream}").ToString());
        File.WriteAllText(head, "broken\n");
        Assert.Throws<InvalidDataException>(() => repo.FindUpstream());
    }

    [Fact]
    public void UnbornAndDetachedHeadDoNotHideNamedTrackingOrConflateUnmappedWithAbsent()
    {
        using var fixture = new ReaderFixture(false, false);
        Configure(fixture);
        var repo = Repository.Open(fixture.DirectoryPath);
        File.Delete(Path.Combine(fixture.DirectoryPath, "refs/heads/main"));
        Assert.Equal(fixture.TaggedCommitId, repo.Resolve("@{upstream}").ToString());
        Assert.Null(repo.FindUpstream("local")!.Id);
        Assert.Null(repo.FindUpstream("unmapped")!.TrackingRef);
        Assert.Null(repo.FindUpstream("no"));
        Assert.Throws<KeyNotFoundException>(() => repo.Resolve("no@{u}"));
        Assert.Throws<KeyNotFoundException>(() => repo.Resolve("unmapped@{u}"));
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "HEAD"), fixture.FirstCommitId + "\n");
        Assert.Null(repo.FindUpstream());
        Assert.Throws<KeyNotFoundException>(() => repo.Resolve("@{upstream}"));
        Assert.Equal(fixture.TaggedCommitId, repo.Resolve("main@{upstream}").ToString());
        Assert.Throws<ArgumentException>(() => repo.FindUpstream("../bad"));
    }

    [Theory]
    [InlineData("+refs/heads/*:refs/remotes/../*")]
    [InlineData("refs/heads/*:refs/remotes/origin")]
    [InlineData("^refs/heads/a:refs/remotes/other")]
    [InlineData("refs/heads/*/*:refs/cache/*")]
    public void RejectsMalformedRefspecsEvenAfterAValidMapping(string invalid)
    {
        using var fixture = new ReaderFixture(false, false);
        Configure(fixture);
        File.AppendAllText(Path.Combine(fixture.DirectoryPath, "config"), $"\n[remote \"origin\"] fetch = {invalid}\n");
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Throws<InvalidDataException>(() => repo.Resolve("@{u}"));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrackingNamesAndRevisionsMatchGit(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        Configure(fixture);
        var dir = fixture.DirectoryPath;
        var repo = Repository.Open(dir);
        foreach (var branch in new[] { "", "HEAD", "main", "local", "another" })
        {
            var name = branch + "@{upstream}";
            var upstream = repo.FindUpstream(branch.Length == 0 ? null : branch)!;
            var full = await GitCli.RunAsync(dir, "rev-parse", "--symbolic-full-name", "--verify", name);
            Assert.Equal(upstream.TrackingRef + "\n", Encoding.UTF8.GetString(full));
            await CheckRevision(name + "^{commit}");
        }
        await GitCli.RunAsync(dir, "pack-refs", "--all");
        await CheckRevision("main@{u}~1");
        await GitCli.RunAsync(dir, "update-ref", "-d", "refs/heads/main");
        await CheckRevision("@{upstream}");
        await GitCli.RunAsync(dir, "update-ref", "--no-deref", "HEAD", fixture.FirstCommitId);
        await CheckRevision("main@{u}");
        await Missing("@{u}");
        await GitCli.RunAsync(dir, "update-ref", "-d", Tracking);
        await Missing("main@{u}");
        await Missing("unmapped@{u}");

        async Task CheckRevision(string name)
        {
            var id = await GitCli.RunAsync(dir, "rev-parse", "--verify", name);
            Assert.Equal(repo.Resolve(name) + "\n", Encoding.ASCII.GetString(id));
        }

        async Task Missing(string name)
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => GitCli.RunAsync(dir, "rev-parse", "--verify", name));
            Assert.Throws<KeyNotFoundException>(() => repo.Resolve(name));
        }
    }
}
