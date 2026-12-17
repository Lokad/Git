using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.AuthorTests;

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
            repo.PushOverProtocolAsync(new GitConnection(target.DirectoryPath, lose), commands, true, default);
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
        var service = new GitConnection(target.DirectoryPath, false,
            () => remote.UpdateReferences([new(Branch, new(tip), new(other))], Actor, "concurrent"));
        var result = await repo.PushOverProtocolAsync(service, [new(Branch, first, Lease: new(tip)), new(Tag, first)], true, default);
        Assert.All(result.Updates, r => Assert.Equal(GitPushStatus.Rejected, r.Status));
        Assert.Equal(other, remote.Resolve(Branch));
        Assert.Null(remote.FindReference(Tag));
        remote.SetConfigValues("receive", null, "denyDeletes", ["true"]);
        var partial = await repo.PushOverProtocolAsync(new GitConnection(target.DirectoryPath),
            [new(Branch, null), new(Tag, first)], false, default);
        Assert.Equal(GitPushStatus.Rejected, partial.Updates[0].Status);
        Assert.Equal(GitPushStatus.Updated, partial.Updates[1].Status);
        Assert.Equal(first, remote.Resolve(Tag));
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");
    }

    private sealed class GitConnection(string root, bool drop = false, Action? before = null) : IPushConnection
    {
        public async ValueTask<Stream> ExchangeAsync(ReadOnlyMemory<byte> request, CancellationToken token) =>
            new MemoryStream(await GitCli.RunAsync(root, "receive-pack", "--stateless-rpc", "--advertise-refs", "."));

        public async ValueTask<Stream> SendAsync(Stream commands, CancellationToken token)
        {
            using var memory = new MemoryStream();
            await commands.CopyToAsync(memory, token);
            before?.Invoke();
            var response = await GitCli.RunWithInputAsync(root, memory.ToArray(), "receive-pack", "--stateless-rpc", ".");
            return new MemoryStream(drop ? [] : response);
        }

        public ValueTask CompleteAsync(CancellationToken token) => ValueTask.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
