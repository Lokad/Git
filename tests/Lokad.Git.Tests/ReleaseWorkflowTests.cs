using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class ReleaseWorkflowTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-release-");
    private string At(string name) => Path.Combine(_root.FullName, name);
    private const string Main = "refs/heads/main", Release = "refs/heads/release";
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(GitPullMode.Merge)]
    [InlineData(GitPullMode.Rebase)]
    public async Task PullIntegratesOnlyTheConfiguredBranchAfterARefusedFastForward(GitPullMode mode)
    {
        var remote = Repository.Init(At("remote"), new() { Bare = true });
        var root = Commit(remote, [], ("a", "initial"));
        remote.CreateBranch("main", root, Actor);
        remote.CreateBranch("dev", root, Actor);
        var repo = Repository.Clone(At("remote"), At("work"), "dev");
        var upstream = Commit(remote, [root], ("a", "remote"));
        remote.UpdateReferences([new("refs/heads/dev", new(root), new(upstream))], Actor, "advance");
        File.WriteAllText(At("work/new"), "local");
        repo.StageAll();
        var local = repo.Commit(Author, Actor, "local\n"u8);
        await Assert.ThrowsAsync<InvalidOperationException>(() => repo.PullAsync(Actor, GitPullMode.FastForwardOnly));
        Assert.Equal(local, repo.Resolve("HEAD"));
        Assert.Equal(upstream, repo.Resolve("@{upstream}"));
        var result = await repo.PullAsync(Actor, mode);
        var expected = mode == GitPullMode.Merge ? new[] { local, upstream } : [upstream];
        Assert.Equal(expected, repo.ReadCommit(result.Head).Parents);
        Assert.Equal("remote", File.ReadAllText(At("work/a")));
        Assert.Equal("local", File.ReadAllText(At("work/new")));
        Assert.Equal(local, repo.Resolve("ORIG_HEAD"));
        Assert.Empty(repo.Status());
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task ReleasesFastForwardTagsMergesAndProtectsARacingUpdate(GitObjectFormat format)
    {
        var remote = Repository.Init(At("remote"), new() { Bare = true, Format = format });
        var root = Commit(remote, [], ("source", "initial"));
        var next = Commit(remote, [root], ("source", "ready"));
        remote.CreateBranch("main", next, Actor);
        remote.CreateBranch("release", root, Actor);
        var repo = Repository.Clone(At("remote"), At("work"));
        repo.CreateBranch("release", repo.Resolve("origin/release"), Actor);
        repo.Checkout("release", Actor);
        var result = repo.Merge(next, Actor, GitMergeMode.FastForwardOnly);
        Assert.Equal(GitIntegrationStatus.FastForwarded, result.Status);
        var tag = repo.CreateAnnotatedTag("v2", result.Head, Actor, "release\n"u8);
        var published = repo.Push("origin", [new(Release, result.Head), new("refs/tags/v2", tag)], Actor, new() { Atomic = true });
        Assert.All(published.Updates, r => Assert.Equal(GitPushStatus.Updated, r.Status));
        repo.Checkout("main", Actor);
        File.WriteAllText(At("work/notes"), "released");
        repo.StageAll();
        var notes = repo.Commit(Author, Actor, "notes\n"u8);
        var releaseTip = Commit(repo, [next], ("source", "patch"));
        repo.Checkout("release", Actor);
        repo.Merge(releaseTip, Actor, GitMergeMode.FastForwardOnly);
        repo.Push("origin", [new(Release, releaseTip)], Actor);
        repo.Checkout("main", Actor);
        var merge = repo.Merge(releaseTip, Actor, GitMergeMode.NoFastForward);
        Assert.Equal([notes, releaseTip], repo.ReadCommit(merge.Head).Parents);
        var competing = Commit(remote, [next], ("source", "ready"), ("other", "concurrent"));
        remote.UpdateReferences([new(Main, new(next), new(competing))], Actor, "concurrent");
        var lost = repo.Push("origin", [new(Main, merge.Head, Lease: new(next))], Actor);
        Assert.Equal(GitPushStatus.Rejected, Assert.Single(lost.Updates).Status);
        Assert.Equal(competing, remote.Resolve("HEAD"));
        var combined = await repo.PullAsync(Actor, GitPullMode.Merge);
        Assert.Equal([merge.Head, competing], repo.ReadCommit(combined.Head).Parents);
        repo.Push("origin", [new(Main, combined.Head)], Actor);
        await GitCli.RunAsync(_root.FullName, "clone", "--no-local", At("remote"), "fresh");
        var fresh = Repository.Open(At("fresh"));
        Assert.Equal(combined.Head, fresh.Resolve("HEAD"));
        Assert.Equal(next, fresh.PeelTag("v2"));
        Assert.Equal(releaseTip, fresh.Resolve("origin/release"));
        Assert.True(fresh.IsAncestor(competing, combined.Head));
        foreach (var name in new[] { "work", "remote", "fresh" })
            await GitCli.RunAsync(At(name), "fsck", "--strict");
        repo.HardReset(repo.Resolve("HEAD~1"), Actor, At("remote"));
        Assert.Equal(merge.Head, repo.Resolve("HEAD"));
        Assert.Empty(repo.Status());
    }

    [Theory]
    [InlineData(GitPullMode.FastForwardOnly)]
    [InlineData(GitPullMode.Merge)]
    [InlineData(GitPullMode.Rebase)]
    public async Task ShallowPullAdvancesWhenTheCurrentTipIsTheBoundary(GitPullMode mode)
    {
        var remote = Repository.Init(At("remote"), new() { Bare = true });
        var root = Commit(remote, [], ("x", "base"));
        var first = Commit(remote, [root], ("x", "first"));
        remote.CreateBranch("main", first, Actor);
        var repo = Repository.Init(At("work"));
        repo.AddRemote("origin", remote.GitDirectory);
        repo.Fetch("origin", Actor, new() { Depth = 1 });
        repo.HardReset(first, Actor, remote.GitDirectory);
        repo.SetConfigValues("branch", "main", "remote", ["origin"]);
        repo.SetConfigValues("branch", "main", "merge", [Main]);
        var next = Commit(remote, [first], ("x", "next"));
        remote.UpdateReferences([new(Main, new(first), new(next))], Actor, "advance");

        Assert.Equal(GitIntegrationStatus.FastForwarded, (await repo.PullAsync(Actor, mode)).Status);
        Assert.True(repo.IsShallow(first));
        Assert.Equal(next, repo.Resolve("HEAD"));
        Assert.Equal("next", File.ReadAllText(At("work/x")));
        Assert.Equal(GitIntegrationStatus.UpToDate, repo.Merge(first, Actor).Status);
        Assert.Equal(GitIntegrationStatus.UpToDate, repo.Rebase(next, Actor).Status);
    }
}
