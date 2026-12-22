using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class BranchTagTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-branch-");
    private string Root => _root.FullName;
    private string At(string name) => Path.Combine(Root, name);
    private void Put(string name, string text) => File.WriteAllText(At(name), text);
    public void Dispose() => _root.DeleteFixture();

    [Fact]
    public void CancellationPrecedesMissingTagLookup()
    {
        var repo = Repository.Init(Root);
        var token = new CancellationToken(canceled: true);
        var error = Assert.Throws<OperationCanceledException>(() => repo.PeelTag("missing", token));
        Assert.Equal(token, error.CancellationToken);
        Assert.Throws<KeyNotFoundException>(() => repo.PeelTag("missing"));
    }

    [Fact]
    public async Task SignaturePoliciesCannotSilentlyPublishUnsignedChanges()
    {
        var repo = Repository.Init(Root);
        var first = repo.Commit(Author, Actor, "first"u8, new() { AllowEmpty = true });
        var next = repo.WriteCommit(repo.ReadCommit(first).TreeId, [first], Author, Actor, "next"u8);
        repo.SetConfigValues("gpg", null, "program", ["no-such-program"]);
        repo.SetConfigValues("commit", null, "gpgSign", ["true"]);
        Assert.Throws<NotSupportedException>(() => repo.Commit(Author, Actor, "second"u8, new() { AllowEmpty = true }));
        Assert.Throws<NotSupportedException>(() => repo.Merge(next, Actor, GitMergeMode.NoFastForward));
        repo.SetConfigValues("merge", null, "verifySignatures", ["true"]);
        Assert.Throws<NotSupportedException>(() => repo.Merge(next, Actor));
        repo.SetConfigValues("tag", null, "forceSignAnnotated", ["true"]);
        Assert.Throws<NotSupportedException>(() => repo.CreateAnnotatedTag("v1", first, Actor, "release"u8));
        repo.SetConfigValues("tag", null, "gpgSign", ["true"]);
        Assert.Throws<NotSupportedException>(() => repo.CreateTag("v1", first, Actor));
        Assert.Null(repo.FindReference("v1"));
        Assert.Equal(first, repo.Resolve("HEAD"));
        repo.SetConfigValues("push", null, "gpgSign", ["if-asked"]);
        GitPushUpdate[] updates = [new("refs/heads/main", first)];
        Assert.Throws<NotSupportedException>(() => repo.Push("origin", updates, Actor));
        await Assert.ThrowsAsync<NotSupportedException>(() => repo.PushAsync("origin", updates, Actor));
        repo.SetConfigValues("tag", null, "gpgSign", ["yes", "false"]);
        repo.CreateTag("v1", first, Actor);
        Assert.Equal(first, repo.Resolve("v1"));
    }

    [Fact]
    public void RenameAndDeleteProtectCurrentAndUnmergedBranchesAndCarrySettings()
    {
        var repo = Repository.Init(Root);
        var first = repo.Commit(Author, Actor, "first\n"u8, new() { AllowEmpty = true });
        repo.CreateBranch("next", first, Actor);
        repo.SetConfigValues("branch", "next", "remote", ["."]);
        repo.SetConfigValues("branch", "next", "merge", ["refs/heads/main"]);
        repo.Checkout("next", Actor);
        Put("new", "next");
        repo.StageAll();
        var second = repo.Commit(Author, Actor, "second\n"u8);
        var log = File.ReadAllText(At(".git/logs/refs/heads/next"));
        repo.RenameBranch("next", "release/topic", Actor);
        Assert.Equal("refs/heads/release/topic", repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Equal(first, repo.Resolve("@{upstream}"));
        Assert.Null(repo.FindUpstream("next"));
        Assert.Equal(second, repo.Resolve("release/topic"));
        Assert.Null(repo.FindReference("refs/heads/next"));
        Assert.StartsWith(log, File.ReadAllText(At(".git/logs/refs/heads/release/topic")));
        Assert.False(File.Exists(At(".git/logs/refs/heads/next")));
        Assert.Throws<InvalidOperationException>(() => repo.DeleteBranch("release/topic", Actor, force: true));
        repo.Checkout("main", Actor);
        Assert.Throws<InvalidOperationException>(() => repo.DeleteBranch("release/topic", Actor));
        repo.DeleteBranch("release/topic", Actor, force: true);
        Assert.Null(repo.FindUpstream("release/topic"));
        Assert.Equal("refs/heads/main", Assert.Single(repo.EnumerateBranches()).Name);
        repo.CreateBranch("same", first, Actor);
        repo.DeleteBranch("same", Actor);
    }

    [Fact]
    public void RenameLockFailureKeepsConfigHeadRefAndLog()
    {
        var repo = Repository.Init(Root);
        var id = repo.Commit(Author, Actor, "first"u8, new() { AllowEmpty = true });
        repo.SetConfigValues("branch", "main", "description", ["my branch"]);
        var before = File.ReadAllBytes(At(".git/config"));
        Put(".git/refs/heads/new.lock", "busy");
        Assert.Throws<GitLockException>(() => repo.RenameBranch("main", "new", Actor));
        Assert.Equal(before, File.ReadAllBytes(At(".git/config")));
        Assert.False(File.Exists(At(".git/config.lock")));
        Assert.Equal(id, repo.Resolve("main"));
        Assert.Equal("refs/heads/main", repo.FindReference("HEAD")!.SymbolicTarget);
        Assert.True(File.Exists(At(".git/logs/refs/heads/main")));
        Assert.False(File.Exists(At(".git/logs/refs/heads/new")));
    }

    [Fact]
    public void TagsCanPointAtBlobsAndNestedTagsAndRequireExpectedIds()
    {
        var repo = Repository.Init(Root, new() { Bare = true });
        var blob = repo.WriteObject(GitObjectKind.Blob, "test"u8);
        repo.CreateTag("simple", blob, Actor);
        var annotated = repo.CreateAnnotatedTag("one", blob, Actor, "exact\r\n"u8);
        repo.CreateAnnotatedTag("two", annotated, Actor, "nested"u8);
        Assert.Equal(blob, repo.PeelTag("two"));
        Assert.Equal(blob, repo.PeelTag("simple"));
        Assert.Equal("exact\r\n"u8.ToArray(), repo.ReadTag(annotated).RawMessage.ToArray());
        Assert.Throws<GitReferenceConflictException>(() => repo.CreateTag("one", blob, Actor));
        Assert.Throws<GitReferenceConflictException>(() => repo.DeleteTag("one", blob, Actor));
        repo.DeleteTag("one", annotated, Actor);
        Assert.Equal(2, repo.EnumerateTags().Count());
        Assert.Equal(blob, repo.PeelTag("two"));
        Assert.Throws<ArgumentException>(() => repo.CreateTag("../bad", blob, Actor));
        Assert.Throws<ArgumentException>(() => repo.CreateBranch("-bad", blob, Actor));
        Assert.Throws<InvalidOperationException>(() => repo.CreateBranch("bad", blob, Actor));
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task AlternatesAuthoringAndBranchOperationsWithGit(GitObjectFormat format)
    {
        string work = At("work"), linked = At("linked");
        var repo = Repository.Init(work, new() { Format = format });
        Put("work/a", "initial");
        repo.Stage(new("a"));
        var first = repo.Commit(Author, Actor, "initial\n"u8);
        await GitCli.RunAsync(work, "branch", "feature", "main");
        repo.Checkout("feature", Actor);
        Put("work/a", "feature");
        await GitCli.RunAsync(work, "add", "a");
        repo.Commit(Author, Actor, "work\n"u8);
        var feature = repo.Commit(Author, Actor, "feature\n"u8, new() { Amend = true });
        await GitCli.RunAsync(work, "pack-refs", "--all");
        repo.RenameBranch("feature", "topic", Actor);
        Assert.Equal("refs/heads/topic", Encoding.UTF8.GetString(await GitCli.RunAsync(work, "symbolic-ref", "HEAD")).Trim());
        repo.Checkout("main", Actor);
        await GitCli.RunAsync(work, "worktree", "add", "--quiet", linked, "topic");
        Assert.Throws<InvalidOperationException>(() => repo.RenameBranch("topic", "other", Actor));
        Assert.Throws<InvalidOperationException>(() => repo.DeleteBranch("topic", Actor, true));
        Assert.Throws<InvalidOperationException>(() => repo.Checkout("topic", Actor));
        var merge = repo.WriteCommit(repo.ReadCommit(feature).TreeId, [first, feature], Author, Actor, "merged\n"u8);
        repo.HardReset(merge, Actor);
        var tag = repo.CreateAnnotatedTag("v1", merge, Actor, "release\n"u8);
        repo.CreateTag("stable", merge, Actor);
        await GitCli.RunAsync(work, "pack-refs", "--all");
        Assert.Equal(merge.ToString(), Encoding.ASCII.GetString(await GitCli.RunAsync(work, "rev-parse", "v1^{}")).Trim());
        Assert.Equal(tag.ToString(), Encoding.ASCII.GetString(await GitCli.RunAsync(work, "rev-parse", "v1")).Trim());
        Assert.Equal(merge, repo.PeelTag("v1"));
        Assert.Equal("feature", File.ReadAllText(At("work/a")));
        Assert.Empty(await GitCli.RunAsync(work, "status", "--porcelain"));
        repo.DeleteTag("stable", merge, Actor);
        await GitCli.RunAsync(work, "worktree", "remove", linked);
        repo.DeleteBranch("topic", Actor);
        Assert.Equal("refs/tags/v1", Assert.Single(repo.EnumerateTags()).Name);
        Assert.Equal([first, feature], repo.ReadCommit(repo.Resolve("main")).Parents);
        await GitCli.RunAsync(work, "fsck", "--strict");
    }
}
