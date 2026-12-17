using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class RemoteWriteTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LocalEditsKeepOtherRemotesAndUnrelatedBranchSettings(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        repo.AddRemote("origin", "old");
        repo.AddRemote("Origin", "other");
        repo.SetConfigValues("url", "file:///local/", "insteadOf", ["alias:"]);
        repo.SetConfigValues("remote", "origin", "pushurl", ["a", "b"]);
        repo.SetConfigValues("branch", "main", "remote", ["origin"]);
        repo.SetConfigValues("branch", "main", "merge", ["refs/heads/next"]);
        repo.SetConfigValues("branch", "main", "rebase", ["true"]);
        repo.SetRemoteUrls("origin", ["alias:project", "second"]);
        var remote = repo.FindRemote("origin")!;
        Assert.Equal(["alias:project", "second"], remote.StoredUrls);
        Assert.Equal(["file:///local/project", "second"], remote.FetchUrls);
        Assert.Equal(["+refs/heads/*:refs/remotes/origin/*"], remote.FetchRefSpecs);
        Assert.Equal(["a", "b"], repo.Configuration.Where(e => e.Name == "pushurl").Select(e => e.Value));
        Assert.Equal("refs/remotes/origin/next", repo.FindUpstream()!.TrackingRef);
        repo.RemoveRemoteConfiguration("origin");
        Assert.Null(repo.FindUpstream());
        Assert.Null(repo.FindRemote("origin"));
        Assert.Equal("true", repo.Configuration.Single(e => e.Name == "rebase").Value);
        Assert.Equal(["other"], Assert.Single(repo.EnumerateRemotes()).StoredUrls);
        Assert.Equal(repo.Configuration, Repository.Open(fixture.DirectoryPath).Configuration);
    }

    [Fact]
    public void ChecksTheCurrentFileAndRejectsUnsupportedScopesBeforePublication()
    {
        using var fixture = new ReaderFixture(false, false, empty: true);
        var dir = fixture.DirectoryPath;
        string path = Path.Combine(dir, "config"), global = Path.Combine(dir, "global");
        File.WriteAllText(global, "[remote \"inherited\"] url = outside\n");
        var repo = Repository.Open(dir, new() { GlobalConfigPath = global });
        Repository.Open(dir).AddRemote("origin", "initial");
        var bytes = File.ReadAllBytes(path);
        Assert.Throws<InvalidOperationException>(() => repo.AddRemote("origin", "other"));
        Assert.Throws<NotSupportedException>(() => repo.RemoveRemoteConfiguration("inherited"));
        Assert.Throws<ArgumentException>(() => repo.AddRemote("../bad", "url"));
        Assert.Throws<ArgumentException>(() => repo.SetRemoteUrls("origin", []));
        Assert.Throws<KeyNotFoundException>(() => repo.SetRemoteUrls("missing", ["new"]));
        Assert.Equal(bytes, File.ReadAllBytes(path));
        repo.SetRemoteUrls("origin", ["updated"]);
        Assert.Equal(["updated"], repo.FindRemote("origin")!.StoredUrls);
        Assert.Equal(["outside"], repo.FindRemote("inherited")!.StoredUrls);
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitSeesTheConfiguredUrlsAndFetchMapping(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false, empty: true);
        var dir = fixture.DirectoryPath;
        var repo = Repository.Open(dir);
        repo.AddRemote("origin", "first");
        string Text(byte[] bytes) => Encoding.UTF8.GetString(bytes);
        Assert.Equal("+refs/heads/*:refs/remotes/origin/*\n",
            Text(await GitCli.RunAsync(dir, "config", "--get-all", "remote.origin.fetch")));
        repo.SetRemoteUrls("origin", ["one", "two"]);
        Assert.Equal("one\ntwo\n", Text(await GitCli.RunAsync(dir, "remote", "get-url", "--all", "origin")));
        repo.RemoveRemoteConfiguration("origin");
        Assert.Empty(await GitCli.RunAsync(dir, "remote"));
        await GitCli.RunAsync(dir, "fsck", "--strict");
    }
}
