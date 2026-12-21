using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class ShallowFetchTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-shallow-");
    private string Target => Path.Combine(_root.FullName, "copy");
    private string At(string name) => Path.Combine(Target, name);
    public void Dispose() => _root.DeleteFixture();

    private Repository Create(ReaderFixture source, string? destination = null)
    {
        var repo = Repository.Init(destination ?? Target, new() { Format = ObjectId.Parse(source.TipId).Format });
        repo.AddRemote("origin", new Uri(source.DirectoryPath).AbsoluteUri);
        return repo;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FetchesExactlyOneCommitThenDeepensAndUnshallows(bool sha256)
    {
        using var source = new ReaderFixture(sha256, true);
        var repo = Create(source);
        var tip = ObjectId.Parse(source.TipId);
        var parent = ObjectId.Parse(source.TaggedCommitId);
        var first = ObjectId.Parse(source.FirstCommitId);
        var result = repo.Fetch("origin", Ada, new() { ExactCommit = tip, Depth = 1 });
        Assert.Equal(tip, result.FetchHead);
        Assert.Empty(result.Updates);
        Assert.Empty(repo.EnumerateReferences());
        Assert.Null(repo.FindReference("HEAD")?.Id);
        Assert.True(repo.IsShallow(tip));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(parent));
        Assert.Throws<ShallowHistoryException>(() => repo.Resolve("FETCH_HEAD~1"));
        Assert.Equal(tip, repo.Checkout("FETCH_HEAD", Ada));
        Assert.Null(repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(At(ReaderFixture.FilePath)));
        var deeper = repo.Fetch("origin", Ada, new() { ExactCommit = tip, Deepen = 1 });
        Assert.True(deeper.ReceivedObjects > 0);
        Assert.False(repo.IsShallow(tip));
        Assert.True(repo.IsShallow(parent));
        Assert.Equal(parent, repo.Resolve("HEAD~1"));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(first));
        repo.Fetch("origin", Ada, new() { ExactCommit = tip, Unshallow = true });
        Assert.False(File.Exists(At(".git/shallow")));
        Assert.Equal(first, repo.Resolve("HEAD~2"));
        Assert.Equal([tip, parent, first], repo.WalkHistory(tip).Select(c => c.Id));
    }

    [Fact]
    public void DeepenFollowsTheRequestedTipAndPreservesUnrelatedBoundaries()
    {
        using var source = new ReaderFixture(false, false);
        using var other = new ReaderFixture(false, false);
        var repo = Create(source);
        repo.AddRemote("other", new Uri(other.DirectoryPath).AbsoluteUri);
        var unrelated = ObjectId.Parse(other.Commit(other.TipTreeId, null, 1700000300, "other\n"));
        repo.Fetch("other", Ada, new() { ExactCommit = unrelated, Depth = 1 });
        var tip = ObjectId.Parse(source.TipId);
        repo.Fetch("origin", Ada, new() { ExactCommit = tip, Depth = 1 });

        var next = ObjectId.Parse(source.Commit(source.TipTreeId, source.TipId, 1700000400, "next\n"));
        repo.Fetch("origin", Ada, new() { ExactCommit = next, Deepen = 1 });
        Assert.True(repo.IsShallow(unrelated));
        Assert.False(repo.IsShallow(tip));
        Assert.True(repo.IsShallow(ObjectId.Parse(source.TaggedCommitId)));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(source.FirstCommitId)));
    }

    [Fact]
    public void RejectsSubstitutionAndLeavesPreviousResultAndCheckoutIntact()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Create(source);
        var exact = ObjectId.Parse(source.TaggedCommitId);
        repo.Fetch("origin", Ada, new() { ExactCommit = exact, Depth = 1 });
        repo.Checkout("FETCH_HEAD", Ada);
        File.WriteAllText(At("old.txt"), "mine");
        var prior = File.ReadAllBytes(At(".git/FETCH_HEAD"));
        foreach (var request in new[] { source.BlobId, source.TagId, new string('1', 40) })
            Assert.Throws<GitFetchRejectedException>(() =>
                repo.Fetch("origin", Ada, new() { ExactCommit = ObjectId.Parse(request), Depth = 1 }));
        Assert.Equal(prior, File.ReadAllBytes(At(".git/FETCH_HEAD")));
        Assert.Equal("mine", File.ReadAllText(At("old.txt")));
        Assert.Equal(exact, repo.Resolve("HEAD"));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(source.TipId)));
        Assert.True(repo.IsShallow(exact));
        Assert.Empty(repo.EnumerateReferences());
    }

    [Fact]
    public void LockedFetchHeadPreventsShallowOrTrackingPublicationAndAllowsRetry()
    {
        using var source = new ReaderFixture(false, true);
        var repo = Create(source);
        File.WriteAllText(At(".git/FETCH_HEAD.lock"), "busy");
        var options = new GitFetchOptions { Depth = 1, Tags = GitFetchTags.None };
        Assert.Throws<GitLockException>(() => repo.Fetch("origin", Ada, options));
        Assert.False(File.Exists(At(".git/shallow")));
        Assert.Empty(repo.EnumerateReferences());
        File.Delete(At(".git/FETCH_HEAD.lock"));
        var result = repo.Fetch("origin", Ada, options);
        var tip = ObjectId.Parse(source.TipId);
        Assert.Equal(tip, repo.Resolve("origin/main"));
        Assert.True(repo.IsShallow(tip));
        Assert.Single(result.Updates);
        Assert.Empty(Directory.GetFiles(At(".git"), "*.lock", SearchOption.AllDirectories));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitAgreesOnReachableHistoryAfterEveryDepthChange(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Create(source);
        string native = Path.Combine(_root.FullName, "native");
        Create(source, native);
        var exact = ObjectId.Parse(source.TipId);
        await Compare("--depth=1", new() { ExactCommit = exact, Depth = 1 });
        await Compare("--deepen=1", new() { ExactCommit = exact, Deepen = 1 });
        await Compare("--unshallow", new() { ExactCommit = exact, Unshallow = true });
        async Task Compare(string flag, GitFetchOptions options)
        {
            await GitCli.RunAsync(native, "fetch", "--no-tags", flag, "origin", source.TipId);
            repo.Fetch("origin", Ada, options);
            await GitCli.RunAsync(Target, "fsck", "--strict");
            await Equal("rev-parse", "--is-shallow-repository", "FETCH_HEAD");
            await Equal("rev-list", "--objects", "FETCH_HEAD");
            async Task Equal(params string[] args) =>
                Assert.Equal(await GitCli.RunAsync(native, args), await GitCli.RunAsync(Target, args));
        }
    }
}
