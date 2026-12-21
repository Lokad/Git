using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.AuthorTests;
using static Lokad.Git.Tests.TreeMergeTests;

namespace Lokad.Git.Tests;

public sealed class ReftableTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-ref-storage-");
    private string Root => _root.FullName;
    private string At(string name) => Path.Combine(Root, name);
    private string List => At(".git/reftable/tables.list");
    public void Dispose() => _root.Delete(true);

    [Theory]
    [InlineData(GitReferenceStorage.Files)]
    [InlineData(GitReferenceStorage.Reftable)]
    public void ReferenceReadsHonorCancellationEvenAfterWarmup(GitReferenceStorage storage)
    {
        var repo = Repository.Init(Root, new() { ReferenceStorage = storage });
        var tip = Commit(repo, []);
        repo.CreateBranch("main", tip, Actor);
        repo.CreateBranch("next", tip, Actor);
        Assert.Equal(tip, repo.FindReference("main")?.Id);

        using var source = new CancellationTokenSource();
        using var refs = repo.EnumerateReferences(source.Token).GetEnumerator();
        Assert.True(refs.MoveNext());
        Assert.Equal("refs/heads/main", refs.Current.Name);
        source.Cancel();
        Assert.Throws<OperationCanceledException>(() => refs.MoveNext());
        Assert.Throws<OperationCanceledException>(() => repo.EnumerateReferences(source.Token).First());
        Assert.Throws<OperationCanceledException>(() => repo.FindReference("main", source.Token));
        Assert.Equal(tip, repo.FindReference("main")?.Id);
        Assert.Equal(2, repo.EnumerateReferences().Count());
    }

    [Theory]
    [InlineData(GitReferenceStorage.Files, GitObjectFormat.Sha1)]
    [InlineData(GitReferenceStorage.Files, GitObjectFormat.Sha256)]
    [InlineData(GitReferenceStorage.Reftable, GitObjectFormat.Sha1)]
    [InlineData(GitReferenceStorage.Reftable, GitObjectFormat.Sha256)]
    public async Task ConditionalBatchFetchAndPrune(GitReferenceStorage storage, GitObjectFormat format)
    {
        var repo = Repository.Init(At("source"), new() { Format = format, ReferenceStorage = storage });
        var observer = Repository.Open(At("source"));
        Assert.Equal(storage, observer.ReferenceStorage);
        Assert.Equal("refs/heads/main", observer.FindReference("HEAD")?.SymbolicTarget);
        Assert.Empty(observer.EnumerateReferences());
        var first = Commit(repo, [], ("a", "initial"));
        var left = Commit(repo, [first], ("a", "left"));
        var right = Commit(repo, [first], ("a", "right"));
        repo.HardReset(first, Actor);
        using var go = new ManualResetEventSlim();
        Task<bool> Writer(Repository source, ObjectId tip) => Task.Run(() =>
        {
            go.Wait();
            try
            {
                source.UpdateReferences([new("refs/heads/main", new(first), new(tip)),
                    new("refs/heads/side", null, new(tip))], Actor, "advance");
                return true;
            }
            catch (Exception e) when (e is GitLockException or GitReferenceConflictException) { return false; }
        });
        var a = Writer(repo, left);
        var b = Writer(observer, right);
        go.Set();
        var results = await Task.WhenAll(a, b);
        Assert.Single(results, x => x);
        var winner = results[0] ? left : right;
        Assert.Equal(winner, observer.Resolve("HEAD"));
        Assert.Equal(winner, observer.Resolve("side"));
        Assert.Throws<GitReferenceConflictException>(() =>
            observer.UpdateReferences([new("refs/heads/main", new(first), new(left))], Actor, "stale"));
        var tag = repo.CreateAnnotatedTag("v1", winner, Actor, "release\n"u8);
        Assert.Equal(tag, observer.Resolve("v1"));
        Assert.Equal(winner, observer.PeelTag("v1"));
        Assert.Equal(["refs/heads/main", "refs/heads/side", "refs/tags/v1"], observer.EnumerateReferences().Select(r => r.Name));

        var mirror = Repository.Init(At("mirror"), new() { Bare = true, Format = format, ReferenceStorage = storage });
        mirror.AddRemote("origin", At("source"));
        mirror.Fetch("origin", Actor);
        Assert.Equal(winner, mirror.Resolve("origin/side"));
        Assert.Equal(winner, mirror.Resolve("FETCH_HEAD"));
        Assert.Equal(winner, mirror.PeelTag("v1"));
        repo.DeleteBranch("side", Actor);
        mirror.Fetch("origin", Actor, new() { Prune = true });
        Assert.Null(mirror.FindReference("origin/side"));
        Assert.Equal(winner, mirror.Resolve("origin/main"));
        Assert.Equal(winner, Repository.Clone(At("source"), At("clone"), bare: true).Resolve("HEAD"));
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void ReadersFollowCompactionAndPruningHonorsSurvivingLogs(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format, ReferenceStorage = GitReferenceStorage.Reftable });
        var observer = Repository.Open(Root);
        var first = Commit(repo, [], ("a", "one"));
        var second = Commit(repo, [first], ("a", "two"));
        repo.HardReset(second, Actor);
        repo.HardReset(first, Actor);
        repo.HardReset(first, Actor);
        repo.RenameBranch("main", "new", Actor);
        Assert.Equal(first, observer.Resolve("ORIG_HEAD"));
        Assert.Equal("refs/heads/new", observer.FindReference("HEAD")?.SymbolicTarget);
        Assert.Null(observer.FindReference("main"));
        repo.UpdateReferences([new("refs/remotes/up/HEAD", null, new("refs/heads/new"))], Actor, "alias");
        Assert.Equal(first, observer.Resolve("up"));
        for (int i = 0; i < 32; i++)
        {
            repo.CreateBranch("next", first, Actor);
            Assert.Equal(first, observer.Resolve("next"));
            repo.DeleteBranch("next", Actor);
            Assert.Null(observer.FindReference("next"));
        }
        var listed = File.ReadAllLines(List);
        Assert.InRange(listed.Length, 1, 16);
        Assert.Equal(listed.Length, Directory.EnumerateFiles(At(".git/reftable"), "*.ref").Count());
        Assert.False(File.Exists(At(".git/packed-refs")));
        var dropped = Commit(repo, [], ("a", "unreachable"));
        repo.CreateBranch("drop", dropped, Actor);
        repo.DeleteBranch("drop", Actor, true);
        Assert.Equal(3, repo.Repack(true).PrunedObjects);
        Assert.Equal(second, Repository.Open(Root).ReadCommit(second).Id);
        Assert.Throws<GitObjectNotFoundException>(() => Repository.Open(Root).ReadCommit(dropped));
    }

    [Fact]
    public async Task EnumeratorsSeeWholeBatchesDuringAppendAndCompaction()
    {
        var repo = Repository.Init(Root, new() { ReferenceStorage = GitReferenceStorage.Reftable, Bare = true });
        var a = Commit(repo, []);
        var b = Commit(repo, [a]);
        const string left = "refs/heads/left", right = "refs/heads/right";
        repo.UpdateReferences([new(left, null, new(a)), new(right, null, new(a))], Actor, "both");
        var observer = Repository.Open(Root);
        // Hold one enumeration across a guaranteed change, even if the
        // scheduler runs the writer to completion before another read.
        using var held = observer.EnumerateReferences().GetEnumerator();
        Assert.True(held.MoveNext());
        Assert.Equal(a, held.Current.Id);
        var writer = Task.Run(() =>
        {
            for (int i = 0; i < 33; i++)
            {
                GitReferenceValue from = new(i % 2 == 0 ? a : b), to = new(i % 2 == 0 ? b : a);
                repo.UpdateReferences([new(left, from, to), new(right, from, to)], Actor, "both");
            }
        });
        try
        {
            do
            {
                var pair = observer.EnumerateReferences().ToArray();
                Assert.Equal(2, pair.Length);
                Assert.Equal(pair[0].Id, pair[1].Id);
                Assert.True(pair[0].Id == a || pair[0].Id == b);
            } while (!writer.IsCompleted);
        }
        finally { await writer; }
        Assert.True(held.MoveNext());
        Assert.Equal(a, held.Current.Id);
        Assert.Equal(b, observer.Resolve("left"));
    }

    [Fact]
    public void FailedPublicationAndMalformedStorageDoNotLoseTheCurrentStack()
    {
        var repo = Repository.Init(Root, new() { ReferenceStorage = GitReferenceStorage.Reftable });
        var tip = Commit(repo, []);
        var refs = new RefStore(RepositoryLayout.Open(Root));
        var list = File.ReadAllBytes(List);
        void Change(Action<ReferenceWriteStep, string>? before = null) =>
            refs.Update(repo, [new("refs/heads/main", null, new(tip))], Actor, "first", default, before);
        File.WriteAllText(List + ".lock", "busy");
        Assert.Throws<GitLockException>(() => Change());
        Assert.Equal("busy", File.ReadAllText(List + ".lock"));
        File.Delete(List + ".lock");
        Assert.Throws<IOException>(() => Change((step, path) =>
        {
            if (step == ReferenceWriteStep.Publish && path == List) throw new IOException("injected");
        }));
        Assert.Equal(list, File.ReadAllBytes(List));
        Assert.Null(repo.FindReference("HEAD")?.Id);
        Assert.Equal(2, Directory.EnumerateFiles(At(".git/reftable")).Count());
        foreach (var name in new[] { "../config", "x/y.ref", "missing.ref", "a.ref\0" })
        {
            File.WriteAllText(List, name + "\n");
            Assert.Throws<InvalidDataException>(() => repo.FindReference("main"));
        }
        File.WriteAllBytes(List, list);
        Change();
        string file = At(".git/reftable/" + File.ReadAllLines(List)[^1]);
        var bytes = File.ReadAllBytes(file);
        bytes[^1] ^= 1;
        File.WriteAllBytes(file, bytes);
        Assert.Throws<InvalidDataException>(() => Repository.Open(Root));
        Assert.Throws<InvalidDataException>(() => repo.Repack(true));
        Assert.Equal(tip, repo.ReadCommit(tip).Id);
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task GitAndManagedWritersShareRefsLogsAndPrivateWorktreeHeads(GitObjectFormat format)
    {
        var repo = Repository.Init(At("source"), new() { ReferenceStorage = GitReferenceStorage.Reftable, Format = format });
        async Task<string> Git(params string[] args) =>
            Encoding.UTF8.GetString(await GitCli.RunAsync(At("source"), args)).Trim();
        Assert.Equal("refs/heads/main", await Git("symbolic-ref", "HEAD"));
        var id = repo.Commit(Author, Actor, "first\n"u8, new() { AllowEmpty = true });
        var tag = repo.CreateAnnotatedTag("v1", id, Actor, "tag\n"u8);
        Assert.Equal(tag.ToString(), await Git("rev-parse", "v1"));
        Assert.Equal(id.ToString(), await Git("rev-parse", "v1^{}"));
        Assert.Equal(id, repo.FindReference("v1")?.PeeledId);
        await Git("config", "user.name", "An author");
        await Git("config", "user.email", "author@example.org");
        await Git("branch", "old");
        repo.RenameBranch("old", "new", Actor);
        Assert.Equal(id.ToString(), await Git("rev-parse", "new@{1}"));
        Assert.Contains("Branch: renamed", await Git("reflog", "show", "new", "--format=%gs"));
        await Git("worktree", "add", At("linked"), "new");
        var linked = Repository.Open(At("linked"));
        Assert.Equal("refs/heads/new", linked.FindReference("HEAD")?.SymbolicTarget);
        Assert.Throws<InvalidOperationException>(() => repo.DeleteBranch("new", Actor, force: true));
        var next = linked.Commit(Author, Actor, "next\n"u8, new() { AllowEmpty = true });
        Assert.Equal(next, repo.Resolve("new"));
        Assert.Equal(id, repo.Resolve("main"));
        Assert.Equal(next.ToString(), await Git("rev-parse", "new"));
        linked.SoftReset(id, Actor);
        Assert.Equal(next, linked.Resolve("ORIG_HEAD"));
        Assert.Null(repo.FindReference("ORIG_HEAD"));
        await Git("pack-refs", "--all");
        await Git("branch", "-m", "main", "renamed");
        Assert.Equal("refs/heads/renamed", repo.FindReference("HEAD")?.SymbolicTarget);
        repo.HardReset(id, Actor);
        Assert.Equal(id.ToString(), await Git("rev-parse", "ORIG_HEAD"));
        Assert.Equal(0, repo.Repack(true).PrunedObjects);
        Assert.Equal(next, Repository.Open(At("source")).ReadCommit(next).Id);
        for (int i = 0; i < 16; i++) repo.CreateBranch($"feature-{i:D2}", id, Actor);
        Assert.Equal(id.ToString(), await Git("rev-parse", "feature-15"));
        await Git("refs", "verify");
        await Git("fsck", "--strict");
    }
}
