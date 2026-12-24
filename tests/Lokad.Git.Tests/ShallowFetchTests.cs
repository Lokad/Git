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

    public enum SnapshotLayout { LooseMetadata, SinglePack, TwoPacks }

    [Theory]
    [InlineData(false, SnapshotLayout.LooseMetadata)]
    [InlineData(true, SnapshotLayout.LooseMetadata)]
    [InlineData(false, SnapshotLayout.SinglePack)]
    [InlineData(true, SnapshotLayout.SinglePack)]
    [InlineData(false, SnapshotLayout.TwoPacks)]
    [InlineData(true, SnapshotLayout.TwoPacks)]
    public void SnapshotKeepsDeltasOnlyWithinTheSelection(bool sha256, SnapshotLayout layout)
    {
        using var source = new ReaderFixture(sha256, false);
        var omitted = PackFixture.Blob("a"u8.ToArray(), sha256);
        var first = PackFixture.Blob("ab"u8.ToArray(), sha256);
        var second = PackFixture.Blob("abc"u8.ToArray(), sha256);
        var tree = source.Tree(("100644 a", first.Id), ("100644 b", second.Id));
        var tip = ObjectId.Parse(source.Commit(tree, null, 1700000000, "snapshot\n"));
        string packs = Path.Combine(source.DirectoryPath, "objects", "pack");
        // The commit and tree can be loose, co-located with the blobs, or
        // in another pack. Duplicate the tree to exercise ID deduplication.
        if (layout == SnapshotLayout.TwoPacks) PackFixture.Write(packs, sha256, [source.Objects[^2], source.Objects[^1]]);
        List<(string Id, string Type, byte[] Data)> objects = [omitted, first, second];
        if (layout != SnapshotLayout.LooseMetadata) objects.Add(source.Objects[^2]);
        if (layout == SnapshotLayout.SinglePack) objects.Add(source.Objects[^1]);
        PackFixture.Write(packs, sha256, objects, (stream, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(stream, 3, omitted.Data);
            if (i == 1) PackFixture.WriteEntry(stream, 7, [1, 2, 0x90, 1, 1, (byte)'b'], Convert.FromHexString(omitted.Id));
            if (i == 2) PackFixture.WriteEntry(stream, 7, [2, 3, 0x90, 2, 1, (byte)'c'], Convert.FromHexString(first.Id));
            if (i == 3) PackFixture.WriteEntry(stream, 2, source.Objects[^2].Data);
            if (i == 4) PackFixture.WriteEntry(stream, 1, source.Objects[^1].Data);
        });

        var repo = Create(source);
        var result = repo.Fetch("origin", Ada, new() { ExactCommit = tip, Depth = 1 });
        Assert.Equal(4, result.ReceivedObjects);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(omitted.Id)));
        string path = Assert.Single(Directory.GetFiles(At(".git/objects/pack"), "*.idx"));
        using var handle = RepositoryFile.OpenRead(path);
        var index = new PackIndex(handle, repo.Format, PackStore.CacheLimit, default);
        using var pack = File.OpenRead(Path.ChangeExtension(path, ".pack"));
        pack.Position = index.FindOffset(ObjectId.Parse(second.Id));
        Assert.Equal(7, (pack.ReadByte() >> 4) & 7);
    }

    [Fact]
    public void OnlyFullVerificationRereadsSnapshotBlobsAlreadyOnTheReceiver()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Create(source);
        var options = new GitFetchOptions { ExactCommit = ObjectId.Parse(source.TipId), Depth = 1 };
        repo.Fetch("origin", Ada, options);
        string id = source.BlobId;
        File.Delete(Path.Combine(source.DirectoryPath, "objects", id[..2], id[2..]));
        Assert.Equal(0, repo.Fetch("origin", Ada, options).ReceivedObjects);
        var strict = Repository.Open(Target, new() { FullVerification = true });
        Assert.Throws<GitObjectNotFoundException>(() => strict.Fetch("origin", Ada, options));
    }

    [Fact]
    public void SnapshotRejectsATreeInPlaceOfABlobBeforePublication()
    {
        using var source = new ReaderFixture(false, false);
        var tree = source.Tree(("100644 file", source.Tree()));
        var tip = ObjectId.Parse(source.Commit(tree, null, 1700000000, "bad file\n"));
        var repo = Create(source);
        Assert.Throws<InvalidDataException>(() => repo.Fetch("origin", Ada, new() { ExactCommit = tip, Depth = 1 }));
        Assert.False(File.Exists(At(".git/shallow")));
        Assert.False(File.Exists(At(".git/FETCH_HEAD")));
        Assert.Empty(Directory.GetFiles(At(".git/objects/pack"), "*.idx"));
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
