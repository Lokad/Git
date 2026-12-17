using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class RemoteTests
{
    private const string Config = """
        [remote "origin"]
            url = old
            url =
            url = work:team/first
            url = work:second
            url = here
            pushurl = elsewhere
            fetch = +refs/heads/*:refs/remotes/origin/*
        [remote "Origin"]
            url = file:///other
        [remote "noUrl"]
            fetch = refs/heads/main
        [remote "publish"]
            url = work:team/repo
            url = unmatched
            url = here
        [remote "explicit"]
            url = here
            pushurl = work:team/override
            pushurl = here
        [url "short/"]
            insteadOf = work:
        [url "https://example.invalid/"]
            insteadOf = work:team/
        [url "other/"]
            insteadOf = work:team/
            insteadOf = short/
            pushInsteadOf = here
        [url "ssh://example.invalid/"]
            pushInsteadOf = work:
        [url "ssh://example.invalid/private/"]
            pushInsteadOf = work:team/
        """;

    [Fact]
    public void SeparatesStoredAndEffectiveUrlsAndNeverFollowsRewriteChains()
    {
        using var fixture = new ReaderFixture(false, false, empty: true);
        File.AppendAllText(Path.Combine(fixture.DirectoryPath, "config"), Config);
        var repo = Repository.Open(fixture.DirectoryPath);
        var origin = Assert.IsType<GitRemote>(repo.FindRemote("origin"));
        Assert.Equal(["old", "", "work:team/first", "work:second", "here"], origin.StoredUrls);
        Assert.Equal(["https://example.invalid/first", "short/second", "here"], origin.FetchUrls);
        Assert.Equal(["+refs/heads/*:refs/remotes/origin/*"], origin.FetchRefSpecs);
        Assert.Equal(["elsewhere"], origin.PushUrls);
        Assert.Equal(["ssh://example.invalid/private/repo", "other/"], repo.FindRemote("publish")!.PushUrls);
        Assert.Equal(["https://example.invalid/override", "here"], repo.FindRemote("explicit")!.PushUrls);
        Assert.Equal(["Origin", "explicit", "noUrl", "origin", "publish"], repo.EnumerateRemotes().Select(r => r.Name));
        Assert.Null(repo.FindRemote("ORIGIN"));
        var fallback = Assert.IsType<GitRemote>(repo.FindRemote("noUrl"));
        Assert.Empty(fallback.StoredUrls);
        Assert.Equal(["noUrl"], fallback.FetchUrls);
    }

    [Fact]
    public void RewritingRepeatedShortUrlsCannotExpandWithoutBound()
    {
        using var fixture = new ReaderFixture(false, false, empty: true);
        File.AppendAllText(Path.Combine(fixture.DirectoryPath, "config"),
            $"[url \"{new string('x', 65536)}\"] insteadOf = z\n[remote \"up\"]\n" +
            string.Concat(Enumerable.Repeat("url = z\n", 64)) + "url = more\n");
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Throws<InvalidDataException>(() => repo.FindRemote("up"));
    }

    [Fact]
    public void ReadsOnlyEnabledScopesAndKeepsCredentialsOutOfDiagnosticText()
    {
        using var fixture = new ReaderFixture(false, false, empty: true);
        var dir = fixture.DirectoryPath;
        var global = Path.Combine(dir, "global");
        File.WriteAllText(global, "[url \"https://secret@example.invalid/\"]\ninsteadOf = alias:\n");
        File.AppendAllText(Path.Combine(dir, "config"), "[include]\npath = extra\n");
        File.WriteAllText(Path.Combine(dir, "extra"), "[remote \"up\"]\nurl = alias:project\n");
        Assert.Null(Repository.Open(dir).FindRemote("up"));
        var includes = new RepositoryOptions { FollowConfigIncludes = true };
        Assert.Equal(["alias:project"], Repository.Open(dir, includes).FindRemote("up")!.FetchUrls);
        var options = new RepositoryOptions { FollowConfigIncludes = true, GlobalConfigPath = global };
        var repo = Repository.Open(dir, options);
        var remote = Assert.IsType<GitRemote>(repo.FindRemote("up"));
        Assert.Equal(["https://secret@example.invalid/project"], remote.FetchUrls);
        Assert.DoesNotContain("secret", remote.ToString()!);
        File.WriteAllText(global, "[includeIf \"gitdir:abc\"] path = file\n");
        Assert.Throws<NotSupportedException>(() => Repository.Open(dir, options));
        File.WriteAllText(global, "[url \"secret\"] insteadOf\n");
        var ex = Assert.Throws<InvalidDataException>(() => Repository.Open(dir, options).FindRemote("up"));
        Assert.DoesNotContain("secret", ex.Message);
        File.Delete(global);
        Directory.CreateDirectory(global);
        Assert.Throws<UnauthorizedAccessException>(() => Repository.Open(dir, options));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FetchAndPushUrlsMatchGitInIsolatedConfiguration(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false, empty: true);
        var dir = fixture.DirectoryPath;
        File.AppendAllText(Path.Combine(dir, "config"), Config);
        foreach (var remote in Repository.Open(dir).EnumerateRemotes())
        {
            var output = await GitCli.RunAsync(dir, "remote", "get-url", "--all", remote.Name);
            Assert.Equal(Encoding.UTF8.GetBytes(string.Join("\n", remote.FetchUrls) + "\n"), output);
            var push = await GitCli.RunAsync(dir, "remote", "get-url", "--push", "--all", remote.Name);
            Assert.Equal(Encoding.UTF8.GetBytes(string.Join("\n", remote.PushUrls) + "\n"), push);
            var first = await GitCli.RunAsync(dir, "remote", "get-url", remote.Name);
            Assert.Equal(Encoding.UTF8.GetBytes(remote.FetchUrls[0] + "\n"), first);
        }
    }
}
