using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class ReceivePackTests
{
    private const string Branch = "refs/heads/release", Tag = "refs/tags/release";

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PublishesToGitAndRecoversAfterALostFinalStatus(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(source.DirectoryPath);
        var remote = Repository.Open(target.DirectoryPath);
        var tip = repo.ResolveCommit("main");
        var first = repo.ResolveCommit("main~2");
        var tag = repo.CreateAnnotatedTag("release", tip, Actor, "release\n"u8);
        var published = await Push([new(Branch, first), new(Tag, tag)]);
        Assert.All(published.Updates, r => Assert.Equal(GitPushStatus.Updated, r.Status));
        Assert.Equal(first, remote.Resolve(Branch));
        Assert.Equal(tip, remote.PeelTag("release"));
        var next = repo.WriteCommit(repo.ReadCommit(tip).TreeId, [tip], Author, Actor, "next\n"u8);
        var lost = await Push([new(Branch, next, Lease: new(first))], lose: true);
        Assert.Equal(1, lost.PackedObjects);
        Assert.Equal(GitPushStatus.Unknown, Assert.Single(lost.Updates).Status);
        Assert.Equal(next, remote.Resolve(Branch));
        var retry = await Push([new(Branch, next)]);
        Assert.Equal(GitPushStatus.UpToDate, Assert.Single(retry.Updates).Status);
        Assert.Equal(0, retry.PackBytes);
        var stale = await Push([new(Branch, first, Lease: new(tip)), new(Tag, null)]);
        Assert.All(stale.Updates, r => Assert.Equal(GitPushStatus.Rejected, r.Status));
        Assert.Equal(tag, remote.Resolve(Tag));
        var deleted = await Push([new(Tag, null)]);
        Assert.Equal(0, deleted.PackBytes);
        Assert.Equal(GitPushStatus.Updated, Assert.Single(deleted.Updates).Status);
        Assert.Null(remote.FindReference(Tag));
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");

        Task<GitPushResult> Push(GitPushUpdate[] commands, bool lose = false) =>
            repo.PushOverProtocolAsync(new GitCliConnection(target.DirectoryPath, "receive-pack", dropReply: lose), commands, true, default);
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ExcludesDivergentRemoteHistoryAtASharedShallowBoundary(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(source.DirectoryPath);
        var remote = Repository.Open(target.DirectoryPath);
        var tip = repo.ReadCommit(repo.Resolve("main"));
        var sibling = repo.WriteCommit(tip.TreeId, [tip.Id], Author, Actor, "sibling\n"u8);
        var next = repo.WriteCommit(tip.TreeId, [tip.Id], Author, Actor, "next\n"u8);
        // The sender has the sibling object without a local ref to it.
        // The remote also advertises an annotation unknown to the sender.
        var initial = await Push("refs/heads/sibling", sibling);
        Assert.Equal(GitPushStatus.Updated, Assert.Single(initial.Updates).Status);
        remote.CreateAnnotatedTag("remote-only", sibling, Actor, "remote\n"u8);
        File.WriteAllText(Path.Combine(repo.CommonDirectory, "shallow"), tip.Id + "\n");
        var parent = source.TaggedCommitId;
        File.Delete(Path.Combine(repo.CommonDirectory, "objects", parent[..2], parent[2..]));

        var result = await Push(Branch, next);
        Assert.Equal(GitPushStatus.Updated, Assert.Single(result.Updates).Status);
        Assert.Equal(1, result.PackedObjects);
        Assert.Equal(next, remote.Resolve(Branch));
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");

        Task<GitPushResult> Push(string name, ObjectId id) => repo.PushOverProtocolAsync(
            new GitCliConnection(target.DirectoryPath, "receive-pack"), [new(name, id)], true, default);
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task OnlySharedBlobsMayBeAbsentFromTheSender(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false);
        var repo = Repository.Open(source.DirectoryPath);
        var remote = Repository.Open(target.DirectoryPath);
        var shared = ObjectId.Parse(source.BlobId);
        var added = repo.WriteObject(GitObjectKind.Blob, "added"u8);
        var tree = repo.WriteTree([
            new(new GitPath("copy"), GitFileMode.Regular, shared),
            new(new GitPath("new"), GitFileMode.Regular, added)
        ]);
        var next = repo.WriteCommit(tree, [repo.Resolve("main")], Author, Actor, "next\n"u8);
        void Remove(string id) => File.Delete(Path.Combine(repo.CommonDirectory, "objects", id[..2], id[2..]));
        Task<GitPushResult> Push(Repository sender) => sender.PushOverProtocolAsync(
            new GitCliConnection(target.DirectoryPath, "receive-pack"), [new(Branch, next)], true, default);

        Remove(source.BlobId);
        var full = Repository.Open(source.DirectoryPath, new() { FullVerification = true });
        Assert.Equal(shared, (await Assert.ThrowsAsync<GitObjectNotFoundException>(() => Push(full))).Id);
        Remove(added.ToString());
        Assert.Equal(added, (await Assert.ThrowsAsync<GitObjectNotFoundException>(() => Push(repo))).Id);
        Assert.Null(remote.FindReference(Branch));
        repo.WriteObject(GitObjectKind.Blob, "added"u8);
        var result = await Push(repo);
        Assert.Equal(3, result.PackedObjects);
        Assert.Equal(next, remote.Resolve(Branch));
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ServerEnforcesExpectedOldValueAndAtomicity(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false);
        var repo = Repository.Open(source.DirectoryPath);
        var remote = Repository.Open(target.DirectoryPath);
        var tip = repo.Resolve("main");
        var first = repo.Resolve("main~2");
        var other = repo.Resolve("main~1");
        remote.CreateBranch("release", tip, Actor);
        var service = new GitCliConnection(target.DirectoryPath, "receive-pack",
            beforeSend: () => remote.UpdateReferences([new(Branch, new(tip), new(other))], Actor, "concurrent"));
        var result = await repo.PushOverProtocolAsync(service, [new(Branch, first, Lease: new(tip)), new(Tag, first)], true, default);
        Assert.All(result.Updates, r => Assert.Equal(GitPushStatus.Rejected, r.Status));
        Assert.Equal(other, remote.Resolve(Branch));
        Assert.Null(remote.FindReference(Tag));
        remote.SetConfigValues("receive", null, "denyDeletes", ["true"]);
        var partial = await repo.PushOverProtocolAsync(new GitCliConnection(target.DirectoryPath, "receive-pack"),
            [new(Branch, null), new(Tag, first)], false, default);
        Assert.Equal(GitPushStatus.Rejected, partial.Updates[0].Status);
        Assert.Equal(GitPushStatus.Updated, partial.Updates[1].Status);
        Assert.Equal(first, remote.Resolve(Tag));
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");
    }
}
