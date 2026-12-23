using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class ReferenceUpdateTests
{
    private static readonly GitIdentity Actor = new("Ada", "ada@example.org",
        DateTimeOffset.FromUnixTimeSeconds(1700001100).ToOffset(TimeSpan.FromMinutes(-210)));
    private const string Main = "refs/heads/main";
    private const string Topic = "refs/heads/topic";
    private const string Tag = "refs/tags/v1";
    private static GitReferenceValue Id(string id) => new(ObjectId.Parse(id));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangesPackedAndSymbolicRefsAndDropsThePeeledLineOnDeletion(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = Id(fixture.TipId);
        var first = Id(fixture.FirstCommitId);
        repo.UpdateReferences([
            new(Main, tip, first), new(Topic, null, tip), new("HEAD", new(Main), new(Topic)),
            new(Tag, Id(fixture.TagId), null)
        ], Actor, "release");
        Assert.Equal(first, repo.FindReference(Main)!.Value);
        Assert.Equal(new GitReferenceValue(Topic), repo.FindReference("HEAD")!.Value);
        Assert.Equal(tip.Id, repo.Resolve("HEAD"));
        Assert.Null(repo.FindReference(Tag));
        var packed = File.ReadAllText(Path.Combine(repo.CommonDirectory, "packed-refs"));
        Assert.DoesNotContain("refs/tags/v1", packed);
        Assert.DoesNotContain("^", packed);
        Assert.Equal(first.Id, repo.FindReference("refs/tags/light")!.Id);
        repo.UpdateReferences([new(Main, first, null), new("HEAD", new(Topic), first)], Actor, "detach");
        Assert.Null(repo.FindReference(Main));
        Assert.Equal(first, repo.FindReference("HEAD")!.Value);
        Assert.False(Directory.Exists(Path.Combine(repo.GitDirectory, "logs")));
        Assert.Empty(Directory.GetFiles(repo.GitDirectory, "*.lock", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritesOrderedReflogsForBranchesAndTheCurrentHead(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        repo.SetConfigValues("core", null, "logallrefupdates", ["true"]);
        var tip = Id(fixture.TipId);
        var first = Id(fixture.FirstCommitId);
        repo.UpdateReferences([new(Main, tip, first), new(Topic, null, tip)], Actor, "reset");
        repo.UpdateReferences([new(Main, first, tip)], Actor, "advance");
        string Log(string name) => Path.Combine(repo.CommonDirectory, "logs", name);
        string Line(string from, string to, string message) =>
            $"{from} {to} Ada <ada@example.org> 1700001100 -0330\t{message}\n";
        string expected = Line(fixture.TipId, fixture.FirstCommitId, "reset") +
            Line(fixture.FirstCommitId, fixture.TipId, "advance");
        Assert.Equal(expected, File.ReadAllText(Log(Main)));
        Assert.Equal(expected, File.ReadAllText(Log("HEAD")));
        Assert.Equal(Line(new string('0', fixture.TipId.Length), fixture.TipId, "reset"), File.ReadAllText(Log(Topic)));
        repo.UpdateReferences([new(Topic, tip, null)], Actor, "delete");
        Assert.False(File.Exists(Log(Topic)));
    }

    [Fact]
    public void RejectsMismatchesAndInvalidPlansBeforeAnyPublication()
    {
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = Id(fixture.TipId);
        var first = Id(fixture.FirstCommitId);
        var before = repo.EnumerateReferences().ToArray();
        void Attempt(params GitReferenceUpdate[] changes) => repo.UpdateReferences(changes, Actor, "attempt");
        var conflict = Assert.Throws<GitReferenceConflictException>(() =>
            Attempt(new(Topic, null, first), new(Main, first, tip)));
        Assert.Equal(Main, conflict.Name);
        Assert.Throws<GitReferenceConflictException>(() => Attempt(new GitReferenceUpdate("HEAD", tip, first)));
        Assert.Throws<InvalidOperationException>(() => Attempt(new GitReferenceUpdate(Topic, null, Id(fixture.BlobId))));
        Assert.Throws<GitObjectNotFoundException>(() =>
            Attempt(new GitReferenceUpdate(Topic, null, Id(new string('e', 40)))));
        Assert.Throws<InvalidDataException>(() =>
            Attempt(new(Topic, null, new(Main)), new(Main, tip, new(Topic))));
        Assert.Throws<ArgumentException>(() => Attempt(new GitReferenceUpdate("HEAD", new(Main), null)));
        Assert.Throws<ArgumentException>(() => Attempt(new GitReferenceUpdate("refs/heads/../bad", null, first)));
        Assert.Throws<ArgumentException>(() => Attempt(new(Topic, null, first), new(Topic, null, tip)));
        Assert.Throws<ArgumentException>(() => Attempt(new GitReferenceUpdate(Topic, null, Id(new string('1', 64)))));
        Assert.Throws<OperationCanceledException>(() => repo.UpdateReferences([new(Topic, null, tip)], Actor,
            "cancelled", new CancellationToken(true)));
        Assert.Equal(before, repo.EnumerateReferences());
        Assert.Empty(Directory.GetFiles(repo.CommonDirectory, "*.lock", SearchOption.AllDirectories));
    }

    [Fact]
    public void OnlyFullVerificationWalksHistoryAndTreesDuringRefUpdates()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath, new() { FullVerification = true });
        var normal = Repository.Open(fixture.DirectoryPath);
        var tip = Id(fixture.TipId);
        void Publish() => repo.UpdateReferences([new(Topic, null, tip)], Actor, "connect");
        Assert.Equal(3, repo.WalkHistory(tip.Id!.Value).Count());
        Assert.Equal("Documentation\nSecond edition.\n", repo.ReadText(tip.Id.Value, new GitPath(ReaderFixture.FilePath)));
        void Delete(string id) => File.Delete(Path.Combine(repo.CommonDirectory, "objects", id[..2], id[2..]));
        Delete(fixture.FirstCommitId);
        normal.CreateBranch("partial", tip.Id!.Value, Actor);
        Assert.Equal(tip, normal.FindReference("refs/heads/partial")!.Value);
        Assert.Equal(fixture.FirstCommitId, Assert.Throws<GitObjectNotFoundException>(Publish).Id.ToString());
        File.WriteAllText(Path.Combine(repo.CommonDirectory, "shallow"), fixture.TaggedCommitId + "\n");
        Delete(fixture.BlobId);
        normal.CreateTag("snapshot", tip.Id.Value, Actor);
        Assert.Equal(fixture.BlobId, Assert.Throws<GitObjectNotFoundException>(Publish).Id.ToString());
        Assert.Null(repo.FindReference(Topic));
        repo.WriteObject(GitObjectKind.Blob, ReaderFixture.FileContent);
        Publish();
        Assert.Equal(tip, repo.FindReference(Topic)!.Value);
    }

    [Fact]
    public void ATagMustStillResolveToAnExistingTarget()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        var id = fixture.TaggedCommitId;
        File.Delete(Path.Combine(repo.CommonDirectory, "objects", id[..2], id[2..]));
        var error = Assert.Throws<GitObjectNotFoundException>(() =>
            repo.CreateTag("copy", ObjectId.Parse(fixture.TagId), Actor));
        Assert.Equal(id, error.Id.ToString());
        Assert.Null(repo.FindReference("refs/tags/copy"));
    }

    [Fact]
    public void PackedNamespacesAndFilesystemLinksCannotBeUsedAsWritableParents()
    {
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        void Add(string name) => repo.UpdateReferences([new(name, null, Id(fixture.FirstCommitId))], Actor, "add");
        Assert.Throws<InvalidOperationException>(() => Add(Main + "/nested"));
        Assert.False(Directory.Exists(Path.Combine(repo.CommonDirectory, "refs", "heads", "main")));
        if (OperatingSystem.IsWindows()) return;
        var other = Directory.CreateDirectory(Path.Combine(repo.CommonDirectory, "unrelated"));
        Directory.CreateSymbolicLink(Path.Combine(repo.CommonDirectory, "refs", "heads", "link"), other.FullName);
        Assert.Throws<NotSupportedException>(() => Add("refs/heads/link/no"));
        Assert.Throws<NotSupportedException>(() =>
            repo.UpdateReferences([new(Topic, null, new("refs/heads/link/no"))], Actor, "symbolic"));
        Assert.Null(repo.FindReference(Topic));
        Assert.Empty(other.GetFileSystemInfos());
    }

    [Fact]
    public async Task CompetingWritersCannotBothReplaceTheSameValue()
    {
        using var fixture = new ReaderFixture(false, true);
        var tip = Id(fixture.TipId);
        async Task<GitReferenceValue?> Attempt(GitReferenceValue value)
        {
            var repo = Repository.Open(fixture.DirectoryPath);
            await Task.Yield();
            try
            {
                repo.UpdateReferences([new(Main, tip, value)], Actor, "race");
                return value;
            }
            catch (Exception ex) when (ex is GitLockException or GitReferenceConflictException) { return null; }
        }
        var results = await Task.WhenAll(Attempt(Id(fixture.FirstCommitId)), Attempt(Id(fixture.TaggedCommitId)));
        var winner = Assert.Single(results.OfType<GitReferenceValue>());
        Assert.Equal(winner, Repository.Open(fixture.DirectoryPath).FindReference(Main)!.Value);
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, "*.lock", SearchOption.AllDirectories));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangesRefAndLogHierarchyAtomically(bool expand)
    {
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        repo.SetConfigValues("core", null, "logAllRefUpdates", ["always"]);
        var store = new RefStore(RepositoryLayout.Open(repo.CommonDirectory));
        var old = expand ? Topic : Topic + "/one/child";
        var next = expand ? Topic + "/one/child" : Topic;
        var tip = Id(fixture.TipId);
        var first = Id(fixture.FirstCommitId);
        string At(string name) => Path.Combine(repo.CommonDirectory, name.Replace('/', Path.DirectorySeparatorChar));
        var table = File.ReadAllText(At("packed-refs"));
        File.WriteAllText(At("packed-refs"), table.Replace($"{Main}\n", $"{Main}\n{fixture.FirstCommitId} {old}\n"));
        store.Update(repo, [new(old, first, tip)], Actor, "override", default);
        byte[] packed = File.ReadAllBytes(At("packed-refs"));
        byte[] log = File.ReadAllBytes(At("logs/" + old));
        GitReferenceUpdate[] changes = [new(next, null, tip), new(old, tip, null), new(Main, tip, first)];

        void Unchanged()
        {
            Assert.Equal(tip, repo.FindReference(old)!.Value);
            Assert.Null(repo.FindReference(next));
            Assert.Equal(tip, repo.FindReference(Main)!.Value);
            Assert.Equal(packed, File.ReadAllBytes(At("packed-refs")));
            Assert.Equal(log, File.ReadAllBytes(At("logs/" + old)));
            Assert.False(File.Exists(At("logs/" + next)));
            Assert.Empty(Directory.GetFiles(repo.CommonDirectory, "*.lock", SearchOption.AllDirectories));
        }

        Assert.Throws<GitReferenceConflictException>(() => store.Update(repo,
            [new(old, first, null), new(next, null, tip)], Actor, "stale", default));
        Unchanged();
        File.WriteAllText(At(old + ".lock"), "held");
        Assert.Throws<GitLockException>(() => store.Update(repo, changes, Actor, "lock", default));
        Assert.Equal("held", File.ReadAllText(At(old + ".lock")));
        File.Delete(At(old + ".lock"));
        Unchanged();

        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => store.Update(repo, changes, Actor, "cancel", stop.Token,
            (step, path) => { if (step == MetadataWriteStep.Write && path == At(next)) stop.Cancel(); }));
        Unchanged();
        var error = Assert.Throws<IOException>(() => store.Update(repo, changes, Actor, "fail", default, (step, path) =>
        {
            if (step == MetadataWriteStep.Publish && path == At(Main)) throw new IOException("injected");
        }));
        Assert.Equal("injected", error.Message);
        Unchanged();

        store.Update(repo, changes, Actor, "switch", default);
        Assert.Null(repo.FindReference(old));
        Assert.Equal(tip, repo.FindReference(next)!.Value);
        Assert.Equal(first, repo.FindReference(Main)!.Value);
        Assert.DoesNotContain(old, File.ReadAllText(At("packed-refs")));
        Assert.False(File.Exists(At("logs/" + old)));
        Assert.EndsWith("\tswitch\n", File.ReadAllText(At("logs/" + next)));
        Assert.Empty(Directory.GetFiles(repo.CommonDirectory, "*.lock", SearchOption.AllDirectories));
    }

    [Fact]
    public void ANewRefCanReplaceOnlyEmptyDirectories()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        var parent = Path.Combine(repo.CommonDirectory, Topic);
        var child = Path.Combine(parent, "one", "two");
        Directory.CreateDirectory(child);
        var tip = Id(fixture.TipId);
        void Add() => repo.UpdateReferences([new(Topic, null, tip)], Actor, "create");
        foreach (var name in new[] { "other", "other.lock" })
        {
            var path = Path.Combine(child, name);
            File.WriteAllText(path, fixture.FirstCommitId + "\n");
            Assert.ThrowsAny<IOException>(Add);
            Assert.Equal(fixture.FirstCommitId + "\n", File.ReadAllText(path));
            File.Delete(path);
        }
        var busy = Directory.CreateDirectory(Path.Combine(child, "busy.lock"));
        Assert.Throws<GitLockException>(Add);
        busy.Delete();
        if (!OperatingSystem.IsWindows())
        {
            var other = Directory.CreateDirectory(Path.Combine(repo.CommonDirectory, "outside"));
            string link = Path.Combine(child, "link");
            Directory.CreateSymbolicLink(link, other.FullName);
            Assert.Throws<NotSupportedException>(Add);
            Assert.True(Directory.Exists(other.FullName));
            Directory.Delete(link);
        }
        Add();
        Assert.Equal(tip, repo.FindReference(Topic)!.Value);
        Assert.Empty(Directory.GetFiles(repo.CommonDirectory, "*.lock", SearchOption.AllDirectories));
    }

    [Fact]
    public void FailedRefPublicationRollsBackLogsAndPackedTagRemoval()
    {
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        repo.SetConfigValues("core", null, "logAllRefUpdates", ["always"]);
        var store = new RefStore(RepositoryLayout.Open(fixture.DirectoryPath));
        var packed = Path.Combine(fixture.DirectoryPath, "packed-refs");
        byte[] before = File.ReadAllBytes(packed);
        var first = Id(fixture.FirstCommitId);
        var failure = Assert.Throws<IOException>(() => store.Update(repo, [
            new(Tag, Id(fixture.TagId), null), new(Main, Id(fixture.TipId), first), new(Topic, null, first)
        ], Actor, "attempt", default, (step, path) =>
        {
            if (step == MetadataWriteStep.Publish && path == Path.Combine(repo.CommonDirectory, "refs", "heads", "topic"))
                throw new IOException("injected");
        }));
        Assert.Equal("injected", failure.Message);
        Assert.Equal(before, File.ReadAllBytes(packed));
        Assert.Equal(fixture.TipId, repo.ResolveCommit("HEAD").ToString());
        Assert.Equal(fixture.TaggedCommitId, repo.ResolveCommit(Tag).ToString());
        Assert.Null(repo.FindReference(Topic));
        Assert.Empty(Directory.GetFiles(Path.Combine(repo.CommonDirectory, "logs"), "*", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetFiles(repo.CommonDirectory, "*.lock", SearchOption.AllDirectories));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitReadsPublishedRefsAndLogsWithItsOwnPackedAndLinkedWorktreeUpdates(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var root = fixture.DirectoryPath;
        var repo = Repository.Open(root);
        repo.SetConfigValues("core", null, "logAllRefUpdates", ["true"]);
        await GitCli.RunAsync(root, "pack-refs", "--all");
        var first = Id(fixture.FirstCommitId);
        var tip = Id(fixture.TipId);
        repo.UpdateReferences([new(Topic, null, first), new(Tag, Id(fixture.TagId), null)], Actor, "create");
        var path = Path.Combine(root, "checkout");
        await GitCli.RunAsync(root, "worktree", "add", "--quiet", path, "topic");
        var linked = Repository.Open(path);
        linked.UpdateReferences([new(Topic, first, tip)], Actor, "advance");
        Assert.Equal(tip.Id, repo.FindReference(Topic)!.Id);
        Assert.Equal("refs/heads/main", repo.FindReference("HEAD")!.SymbolicTarget);
        Assert.Equal("refs/heads/topic", linked.FindReference("HEAD")!.SymbolicTarget);
        Assert.False(File.Exists(Path.Combine(root, "logs", "HEAD")));
        Assert.True(File.Exists(Path.Combine(linked.GitDirectory, "logs", "HEAD")));
        Assert.Equal(fixture.TipId + "\n", Encoding.ASCII.GetString(await GitCli.RunAsync(path, "rev-parse", "HEAD")));
        Assert.Equal(fixture.FirstCommitId + "\n", Encoding.ASCII.GetString(await GitCli.RunAsync(path, "rev-parse", "HEAD@{1}")));
        Assert.Equal(fixture.FirstCommitId + "\n", Encoding.ASCII.GetString(await GitCli.RunAsync(root, "rev-parse", "topic@{1}")));
        await GitCli.RunAsync(root, "fsck", "--strict");
        await GitCli.RunAsync(root, "update-ref", Topic, fixture.FirstCommitId, fixture.TipId);
        Assert.Throws<GitReferenceConflictException>(() => linked.UpdateReferences([new(Topic, tip, first)], Actor, "stale"));
    }
}
