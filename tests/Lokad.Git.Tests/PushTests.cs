using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class PushTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-push-");
    private string At(string name) => Path.Combine(_root.FullName, name);
    private const string Main = "refs/heads/main", Tag = "refs/tags/v1";
    public void Dispose() => _root.DeleteFixture();

    private (Repository Source, Repository Remote, ObjectId First, ObjectId Next, ObjectId Tag) Setup(
        GitObjectFormat format = GitObjectFormat.Sha1, bool fileUrl = false)
    {
        var repo = Repository.Init(At("source"), new() { Format = format });
        var remote = Repository.Init(At("remote"), new() { Bare = true, Format = format });
        repo.AddRemote("deploy", "https://example.invalid/read");
        repo.SetConfigValues("remote", "deploy", "pushurl",
            [fileUrl ? new Uri(remote.GitDirectory).AbsoluteUri : remote.GitDirectory]);
        File.WriteAllText(At("source/test"), "one");
        repo.StageAll();
        var first = repo.Commit(Author, Actor, "first\n"u8);
        File.WriteAllText(At("source/test"), "two");
        var next = repo.Commit(Author, Actor, "next\n"u8, new() { IncludeTracked = true });
        var tag = repo.CreateAnnotatedTag("v1", next, Actor, "tag\n"u8);
        return (repo, remote, first, next, tag);
    }

    [Fact]
    public void LocalPushCanStopAtSharedHistoryButStillRequiresNewBlobs()
    {
        var (repo, remote, first, next, _) = Setup();
        repo.Push("deploy", [new(Main, first)], Actor);
        var shared = Assert.Single(repo.EnumerateFiles(first)).Id;
        var added = Assert.Single(repo.EnumerateFiles(next)).Id;
        string PathOf(ObjectId id) => At($"source/.git/objects/{id.ToString()[..2]}/{id.ToString()[2..]}");
        GitPushResult Push(Repository sender) => sender.Push("deploy", [new(Main, next)], Actor);

        File.Delete(PathOf(shared));
        var strict = Repository.Open(At("source"), new() { FullVerification = true });
        Assert.Equal(shared, Assert.Throws<GitObjectNotFoundException>(() => Push(strict)).Id);
        File.Delete(PathOf(added));
        Assert.Equal(added, Assert.Throws<GitObjectNotFoundException>(() => Push(repo)).Id);
        Assert.Equal(first, remote.Resolve("main"));
        Assert.Equal(added, repo.WriteObject(GitObjectKind.Blob, "two"u8));
        Assert.Equal(3, Push(repo).PackedObjects);
        Assert.Equal(next, remote.Resolve("main"));
        Assert.Equal("one", remote.ReadText(first, new("test")));
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1, false)]
    [InlineData(GitObjectFormat.Sha1, true)]
    [InlineData(GitObjectFormat.Sha256, false)]
    [InlineData(GitObjectFormat.Sha256, true)]
    public void PushesOnlyMissingObjectsAndHonorsLeasesTagsAndDeletion(GitObjectFormat format, bool fileUrl)
    {
        var (repo, remote, first, next, tag) = Setup(format, fileUrl);
        var initial = repo.Push("deploy", [new(Main, first, Lease: new(null))], Actor);
        Assert.Equal(3, initial.PackedObjects);
        Assert.True(initial.PackBytes > 0);
        var result = repo.Push("deploy", [new(Main, next), new(Tag, tag)], Actor, new() { Atomic = true });
        Assert.All(result.Updates, r => Assert.Equal(GitPushStatus.Updated, r.Status));
        Assert.Equal(4, result.PackedObjects);
        var copy = Repository.Clone(At("remote"), At("fresh"));
        Assert.Equal(next, copy.Resolve("main"));
        Assert.Equal(next, copy.PeelTag("v1"));
        Assert.Equal("two", File.ReadAllText(At("fresh/test")));
        var none = repo.Push("deploy", [new(Main, next)], Actor);
        Assert.Equal(GitPushStatus.UpToDate, Assert.Single(none.Updates).Status);
        Assert.Equal(0, none.PackBytes);
        var rejected = repo.Push("deploy", [new(Main, first), new(Tag, first)], Actor);
        Assert.All(rejected.Updates, r => Assert.Equal(GitPushStatus.Rejected, r.Status));
        var stale = repo.Push("deploy", [new(Main, first, Lease: new(first)), new(Tag, null)], Actor, new() { Atomic = true });
        Assert.All(stale.Updates, r => Assert.Equal(GitPushStatus.Rejected, r.Status));
        Assert.Equal(next, remote.Resolve("main"));
        Assert.Equal(tag, remote.Resolve("v1"));
        var reset = repo.Push("deploy", [new(Main, first, Lease: new(next)), new(Tag, null, Lease: new(tag))], Actor);
        Assert.All(reset.Updates, r => Assert.Equal(GitPushStatus.Updated, r.Status));
        Assert.Equal(first, remote.Resolve("main"));
        Assert.Null(remote.FindReference(Tag));
        Assert.Equal(0, reset.PackBytes);
    }

    [Fact]
    public void FullVerificationRechecksExistingObjectsAfterPackPublication()
    {
        var (_, remote, _, next, _) = Setup();
        var repo = Repository.Open(At("source"), new() { FullVerification = true });
        var id = remote.WriteObject(GitObjectKind.Blob, "one"u8).ToString();
        var error = Assert.Throws<GitObjectNotFoundException>(() =>
            repo.PushLocal(remote.GitDirectory, [new(Main, next)], Actor, true, default,
                () => File.Delete(At($"remote/objects/{id[..2]}/{id[2..]}"))));
        Assert.Equal(id, error.Id.ToString());
        Assert.Null(remote.FindReference(Main));
    }

    [Fact]
    public void ConcurrentPublicationInvalidatesLeaseUnderLock()
    {
        var (repo, remote, first, next, tag) = Setup();
        repo.Push("deploy", [new(Main, first)], Actor);
        var other = remote.WriteCommit(remote.ReadCommit(first).TreeId, [first], Author, Actor, "competitor"u8);
        var result = repo.PushLocal(remote.GitDirectory, [new(Main, next, Lease: new(first)), new(Tag, tag)], Actor,
            true, default, () => remote.UpdateReferences([new(Main, new(first), new(other))], Actor, "racing update"));
        Assert.All(result.Updates, r => Assert.Equal(GitPushStatus.Rejected, r.Status));
        Assert.Equal(other, remote.Resolve("main"));
        Assert.Null(remote.FindReference(Tag));
        remote.SetConfigValues("receive", null, "denyNonFastForwards", ["true"]);
        var leased = repo.Push("deploy", [new(Main, next, Lease: new(other))], Actor);
        Assert.Equal(GitPushStatus.Rejected, Assert.Single(leased.Updates).Status);
        var partial = repo.Push("deploy", [new(Main, next, Force: true), new(Tag, tag)], Actor);
        Assert.Equal(GitPushStatus.Rejected, partial.Updates[0].Status);
        Assert.Equal(GitPushStatus.Updated, partial.Updates[1].Status);
        Assert.Equal(other, remote.Resolve("main"));
        Assert.Equal(tag, remote.Resolve("v1"));
        remote.SetConfigValues("receive", null, "denyNonFastForwards", ["false"]);
        repo.Push("deploy", [new(Main, next, Force: true)], Actor);
        Assert.Equal(next, remote.Resolve("main"));
    }

    [Fact]
    public void RefusesAmbiguousUrlsActiveBranchesAndInterruptedTransactions()
    {
        var (repo, remote, first, next, tag) = Setup();
        var active = Repository.Init(At("active"));
        repo.SetConfigValues("remote", "deploy", "pushurl", [active.WorkingDirectory, remote.GitDirectory]);
        Assert.Throws<InvalidOperationException>(() => repo.Push("deploy", [new(Main, first)], Actor));
        var rejected = repo.Push("deploy", [new(Main, first)], Actor, new() { DestinationIndex = 0 });
        Assert.Equal(GitPushStatus.Rejected, rejected.Updates[0].Status);
        using var cts = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => repo.PushLocal(remote.GitDirectory,
            [new(Main, next), new(Tag, tag)], Actor, true, cts.Token, cts.Cancel));
        Assert.Null(remote.FindReference(Main));
        Assert.Null(remote.FindReference(Tag));
        Assert.Empty(Directory.GetDirectories(At("remote/objects"), "incoming-*"));
        File.WriteAllText(At("remote/refs/tags/v1.lock"), "busy");
        var blocked = repo.Push("deploy", [new(Main, next), new(Tag, tag)], Actor, new() { DestinationIndex = 1, Atomic = true });
        Assert.All(blocked.Updates, r => Assert.Equal(GitPushStatus.Rejected, r.Status));
        Assert.Null(remote.FindReference(Main));
        Assert.Equal("busy", File.ReadAllText(At("remote/refs/tags/v1.lock")));
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1, false)]
    [InlineData(GitObjectFormat.Sha256, true)]
    public async Task FreshGitCloneVerifiesPushedBranchTagAndPackedDeletion(GitObjectFormat format, bool fileUrl)
    {
        var (repo, remote, _, next, tag) = Setup(format, fileUrl);
        repo.Push("deploy", [new(Main, next), new(Tag, tag)], Actor, new() { Atomic = true });
        await GitCli.RunAsync(_root.FullName, "clone", "--no-local", remote.GitDirectory, "fresh");
        var check = Repository.Open(At("fresh"));
        Assert.Equal(next, check.Resolve("main"));
        Assert.Equal(next, check.PeelTag("v1"));
        await GitCli.RunAsync(remote.GitDirectory, "pack-refs", "--all");
        repo.Push("deploy", [new(Tag, null)], Actor);
        Assert.Null(remote.FindReference(Tag));
        await GitCli.RunAsync(remote.GitDirectory, "fsck", "--strict");
        await GitCli.RunAsync(At("fresh"), "fsck", "--strict");
    }

    [GitTheory]
    [InlineData(GitReferenceStorage.Files)]
    [InlineData(GitReferenceStorage.Reftable)]
    public async Task LinkedCheckoutDuringPushRejectsAtomicBatch(GitReferenceStorage storage)
    {
        var remote = Repository.Init(At("receiver"), new() { ReferenceStorage = storage });
        var first = Commit(remote, [], ("x", "base"));
        remote.HardReset(first, Actor);
        var sender = Repository.Clone(At("receiver"), At("sender"), bare: true);
        var next = Commit(sender, [first], ("x", "next"));
        remote.CreateBranch("topic", first, Actor);
        await GitCli.RunAsync(At("receiver"), "worktree", "add", "--quiet", "--detach", At("linked"));
        var linked = Repository.Open(At("linked"));

        var result = sender.PushLocal(At("receiver"), [new("refs/heads/topic", next), new(Tag, next)],
            Actor, true, default, afterPack: () => linked.Checkout("topic", Actor));

        Assert.All(result.Updates, update => Assert.Equal(GitPushStatus.Rejected, update.Status));
        Assert.Null(remote.FindReference(Tag));
        Assert.Equal(first, linked.Resolve("HEAD"));
        Assert.Equal("base", File.ReadAllText(At("linked/x")));
        Assert.Empty(linked.Status());
    }
}
