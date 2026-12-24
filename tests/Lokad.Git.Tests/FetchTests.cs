using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class FetchTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-fetch-");
    private string Target => Path.Combine(_root.FullName, "copy");
    private string At(string name) => Path.Combine(Target, name);
    public void Dispose() => _root.DeleteFixture();

    private Repository Mirror(ReaderFixture source, string? name = null)
    {
        var repo = Repository.Init(name ?? Target, new()
        {
            Bare = true, Format = ObjectId.Parse(source.TipId).Format
        });
        repo.AddRemote("origin", new Uri(source.DirectoryPath).AbsoluteUri);
        return repo;
    }

    private static void Put(ReaderFixture source, string name, string? id)
    {
        string path = Path.Combine(source.DirectoryPath, "refs", name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (id == null) File.Delete(path);
        else File.WriteAllText(path, id + "\n");
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FetchHeadMarksSourcesForMergeIndependentlyOfTheirIds(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        Put(source, "tags/data", source.BlobId);
        Put(source, "heads/alias", source.TaggedCommitId);
        Put(source, "heads/topic", source.TaggedCommitId);
        var repo = Mirror(source);
        var topic = ObjectId.Parse(source.TaggedCommitId);
        repo.SetConfigValues("branch", "main", "remote", ["origin"]);
        repo.SetConfigValues("branch", "main", "merge", ["refs/heads/topic"]);

        string[] Candidates() => File.ReadLines(At("FETCH_HEAD")).Select(line => line.Split('\t'))
            .Where(fields => fields[1] == "").Select(fields => fields[2]).ToArray();

        Assert.Equal(topic, repo.Fetch("origin", Ada, new() { Tags = GitFetchTags.All }).FetchHead);
        Assert.Equal(topic, repo.Resolve("FETCH_HEAD"));
        Assert.Equal(["refs/heads/topic"], Candidates());
        string[] sources = ["refs/heads/topic", "refs/heads/main", "refs/tags/light"];
        var result = repo.Fetch("origin", Ada, new() { RefSpecs = ["refs/tags/data", .. sources], Tags = GitFetchTags.All });
        Assert.Equal(topic, result.FetchHead);
        Assert.Equal(sources, Candidates());

        ObjectId? WithoutFile(params string[] specs) => repo.Fetch("origin", Ada, new()
        {
            RefSpecs = specs, Tags = GitFetchTags.None, WriteFetchHead = false
        }).FetchHead;
        Assert.Equal(topic, WithoutFile("refs/tags/data", "refs/heads/topic", "refs/heads/main"));
        Assert.Equal(ObjectId.Parse(source.FirstCommitId), WithoutFile("refs/tags/light", "refs/heads/topic"));
        Assert.Equal(ObjectId.Parse(source.BlobId), WithoutFile("refs/tags/data"));
        Assert.Equal(sources, Candidates());

        repo.SetConfigValues("branch", "main", "merge", []);
        repo.Fetch("origin", Ada);
        Assert.Empty(Candidates());
        repo.SetConfigValues("remote", "origin", "fetch", ["refs/heads/main", "refs/heads/topic"]);
        repo.Fetch("origin", Ada);
        Assert.Equal(["refs/heads/main"], Candidates());
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitMergesTheTrackedBranchAfterFetch(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        Put(source, "heads/topic", source.FirstCommitId);
        await GitCli.RunAsync(_root.FullName, "clone", "-q", "--no-local", "-b", "topic", source.DirectoryPath, Target);
        var repo = Repository.Open(Target);
        var file = At(".git/FETCH_HEAD");
        string[] Candidates() => File.ReadLines(file).Where(s => s.Contains("\t\t")).Select(s => s.Split('\t')[0]).ToArray();
        await GitCli.RunAsync(Target, "fetch", "origin");
        var expected = Candidates();
        foreach (bool protocol in new[] { false, true })
        {
            File.Delete(file);
            var result = protocol
                ? await repo.FetchOverProtocolAsync(new GitCliConnection(source.DirectoryPath, "upload-pack"),
                    repo.FindRemote("origin")!, Ada, new(), null, default)
                : repo.Fetch("origin", Ada);
            Assert.Equal(expected, Candidates());
            Assert.Equal(ObjectId.Parse(source.FirstCommitId), result.FetchHead);
            await GitCli.RunAsync(Target, "merge", "--ff-only", "FETCH_HEAD");
            Assert.Equal(result.FetchHead, repo.Resolve("HEAD"));
        }
    }

    [GitTheory]
    [MemberData(nameof(BranchPruning.Cases), MemberType = typeof(BranchPruning))]
    public async Task PrunesTrackingRefsAcrossBranchHierarchyChanges(bool expand, bool initial, bool separate, bool reftable)
    {
        foreach (bool protocol in new[] { false, true })
        {
            string root = _root.CreateSubdirectory(protocol ? "v2" : "local").FullName;
            await BranchPruning.Compare(root, false, protocol, expand, initial, separate, reftable);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MirrorPrunesInsideRefspecAndPreservesPinsAndExcludedBranches(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        Put(source, "heads/other", source.FirstCommitId);
        Put(source, "heads/private", source.FirstCommitId);
        var repo = Mirror(source);
        var settings = new GitFetchOptions
        {
            Tags = GitFetchTags.None, WriteFetchHead = false, Prune = true,
            RefSpecs = ["+refs/heads/*:refs/builds/*", "^refs/heads/private"]
        };
        var first = repo.Fetch("origin", Ada, settings);
        Assert.True(first.ReceivedBytes > 0);
        Assert.Equal(source.Objects.Count - 1, first.ReceivedObjects);
        Assert.Equal(2, first.Updates.Count);
        Assert.Equal(source.TipId, repo.Resolve("refs/builds/main").ToString());
        Assert.Null(repo.FindReference("refs/builds/private"));
        Assert.Null(repo.FindReference("refs/tags/v1"));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(source.TagId)));
        Assert.False(File.Exists(At("FETCH_HEAD")));

        var pin = new GitReferenceValue(ObjectId.Parse(source.TaggedCommitId));
        repo.UpdateReferences([new("refs/pins/keep", null, pin), new("refs/builds/private", null, pin)], Ada, "pin");
        Put(source, "heads/other", null);
        Put(source, "heads/main", source.FirstCommitId);
        var update = repo.Fetch("origin", Ada, settings);
        Assert.Equal(0, update.ReceivedObjects);
        Assert.Equal(0, update.ReceivedBytes);
        Assert.Equal(2, update.Updates.Count);
        Assert.Null(repo.FindReference("refs/builds/other"));
        Assert.Equal(source.FirstCommitId, repo.Resolve("refs/builds/main").ToString());
        Assert.Equal(pin.Id, repo.Resolve("refs/pins/keep"));
        Assert.Equal(pin.Id, repo.Resolve("refs/builds/private"));
        Assert.Empty(repo.Fetch("origin", Ada, settings).Updates);
        Assert.Single(Directory.GetFiles(At("objects/pack"), "*.pack"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void WorkingFetchKeepsHeadAndHeldReadersWhilePublishingNewObjects(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var old = repo.Resolve("HEAD");
        using var history = repo.WalkHistory(old).GetEnumerator();
        using var tree = repo.EnumerateFiles(old).GetEnumerator();
        using var blob = repo.OpenBlob(ObjectId.Parse(source.BlobId));
        Assert.True(history.MoveNext());
        Assert.True(tree.MoveNext());
        string next = source.Commit(source.TipTreeId, source.TipId, 1700000400, "another\n");
        var id = ObjectId.Parse(next);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(id));
        Put(source, "heads/main", next);
        Put(source, "tags/new", next);
        File.WriteAllText(At("run.sh"), "dirty");
        var result = repo.Fetch("origin", Ada);
        Assert.Equal(1, result.ReceivedObjects);
        Assert.Equal(id, result.FetchHead);
        Assert.Equal(id, repo.Resolve("FETCH_HEAD"));
        Assert.Equal(id, repo.Resolve("@{upstream}"));
        Assert.Equal(id, repo.Resolve("refs/tags/new"));
        Assert.Equal("another", repo.ReadCommit(id).Subject);
        Assert.Equal("dirty", File.ReadAllText(At("run.sh")));
        Assert.Equal(old, repo.Resolve("HEAD"));
        Assert.True(history.MoveNext());
        Assert.Equal(source.TaggedCommitId, history.Current.Id.ToString());
        Assert.True(tree.MoveNext());
        Assert.Equal(new GitPath(ReaderFixture.FilePath), tree.Current.Path);
        var actual = new byte[ReaderFixture.FileContent.Length];
        blob.ReadExactly(actual);
        Assert.Equal(ReaderFixture.FileContent, actual);
        Assert.Empty(repo.Fetch("origin", Ada).Updates);
        Assert.Throws<GitFetchRejectedException>(() =>
            repo.Fetch("origin", Ada, new() { RefSpecs = ["+refs/heads/main:refs/heads/main"] }));
        Assert.Equal(old, repo.Resolve("HEAD"));
    }

    [Fact]
    public void BranchAndTagRewritesRequireForceAndFailuresPreserveAtomicBatch()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Mirror(source);
        GitFetchOptions normal = new() { RefSpecs = ["*:*"], Prune = true };
        GitFetchOptions forced = new() { RefSpecs = ["+*:*"], Prune = true };
        repo.Fetch("origin", Ada, normal);
        var refs = repo.EnumerateReferences().ToArray();
        byte[] fetchHead = File.ReadAllBytes(At("FETCH_HEAD"));
        Put(source, "heads/main", source.FirstCommitId);
        Put(source, "tags/light", null);
        Assert.Throws<GitFetchRejectedException>(() => repo.Fetch("origin", Ada, normal));
        Put(source, "heads/main", source.TipId);
        Put(source, "tags/v1", source.TipId);
        Assert.Throws<GitFetchRejectedException>(() => repo.Fetch("origin", Ada, normal));
        Put(source, "heads/main", source.TaggedCommitId);
        File.WriteAllText(At("refs/tags/v1.lock"), "busy");
        Assert.Throws<GitLockException>(() => repo.Fetch("origin", Ada, forced));
        Assert.Equal("busy", File.ReadAllText(At("refs/tags/v1.lock")));
        File.Delete(At("refs/tags/v1.lock"));
        Assert.Equal(refs, repo.EnumerateReferences());
        Assert.Equal(fetchHead, File.ReadAllBytes(At("FETCH_HEAD")));
        Assert.Empty(Directory.GetFiles(Target, "*.lock", SearchOption.AllDirectories));
        repo.Fetch("origin", Ada, forced);
        Assert.Equal(source.TaggedCommitId, repo.Resolve("main").ToString());
        Assert.Equal(source.TipId, repo.Resolve("v1").ToString());
        Assert.Null(repo.FindReference("refs/tags/light"));
        Assert.Equal(source.TaggedCommitId, repo.Resolve("FETCH_HEAD").ToString());
    }

    [Fact]
    public void RefusesCrossFormatMissingRefsAndBrokenGraphsBeforePublication()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Mirror(source);
        var wrong = Repository.Init(At("other"), new() { Bare = true, Format = GitObjectFormat.Sha256 });
        wrong.AddRemote("origin", source.DirectoryPath);
        Assert.Throws<NotSupportedException>(() => wrong.Fetch("origin", Ada));
        Assert.Throws<OperationCanceledException>(() => repo.Fetch("origin", Ada, cancellationToken: new(true)));
        Assert.Throws<GitFetchRejectedException>(() => repo.Fetch("origin", Ada, new() { RefSpecs = ["refs/heads/nope"] }));
        File.Delete(Path.Combine(source.DirectoryPath, "objects", source.BlobId[..2], source.BlobId[2..]));
        Assert.Throws<GitObjectNotFoundException>(() => repo.Fetch("origin", Ada));
        Assert.Empty(repo.EnumerateReferences());
        Assert.Empty(Directory.GetFiles(At("objects/pack")));
        Assert.Empty(Directory.GetDirectories(At("objects"), "incoming-*"));
        Assert.False(File.Exists(At("FETCH_HEAD")));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedForcedMirrorWithPruningMatchesGit(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Mirror(source);
        string other = Path.Combine(_root.FullName, "reference");
        Mirror(source, other);
        var options = new GitFetchOptions { Prune = true, Force = true, RefSpecs = ["*:*"], Tags = GitFetchTags.All };
        Put(source, "heads/topic", source.TaggedCommitId);
        await Compare();
        Put(source, "heads/topic", null);
        Put(source, "heads/main", source.FirstCommitId);
        Put(source, "tags/v1", source.TipId);
        await Compare();
        await Compare();
        async Task Compare()
        {
            // Explicit API refspecs replace configured mappings, including
            // Git's opportunistic updates of remote-tracking branches.
            await GitCli.RunAsync(other, "fetch", "--refmap=", "--tags", "--prune", "--force", "origin", "*:*");
            repo.Fetch("origin", Ada, options);
            await GitCli.RunAsync(Target, "fsck", "--strict");
            var expected = System.Text.Encoding.UTF8.GetString(await GitCli.RunAsync(other, "show-ref", "--dereference"));
            var actual = System.Text.Encoding.UTF8.GetString(await GitCli.RunAsync(Target, "show-ref", "--dereference"));
            Assert.Equal(expected, actual);
        }
    }

    [Theory]
    [InlineData(GitReferenceStorage.Files, false)]
    [InlineData(GitReferenceStorage.Files, true)]
    [InlineData(GitReferenceStorage.Reftable, false)]
    [InlineData(GitReferenceStorage.Reftable, true)]
    public void CheckoutDuringTransferBlocksBranchUpdateOrPrune(GitReferenceStorage storage, bool prune)
    {
        var repo = Repository.Init(Target, new() { ReferenceStorage = storage });
        var first = Commit(repo, [], ("x", "base"));
        repo.HardReset(first, Ada);
        var source = Repository.Clone(Target, Path.Combine(_root.FullName, "source"), bare: true);
        var next = Commit(source, [first], ("x", "next"));
        source.CreateBranch("extra", next, Ada);
        if (!prune) source.CreateBranch("topic", next, Ada);
        repo.CreateBranch("topic", first, Ada);
        repo.AddRemote("source", source.GitDirectory);
        var options = new GitFetchOptions { RefSpecs = ["+refs/heads/*:refs/heads/*"], Prune = prune };

        Assert.Throws<GitFetchRejectedException>(() => repo.FetchLocal(repo.FindRemote("source")!, Ada, options,
            default, afterPack: () => Repository.Open(Target).Checkout("topic", Ada)));

        Assert.Equal(first, repo.Resolve("topic"));
        Assert.Null(repo.FindReference("refs/heads/extra"));
        Assert.False(File.Exists(At(".git/FETCH_HEAD")));
        Assert.Equal("base", File.ReadAllText(At("x")));
        Assert.Empty(repo.Status());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyFullVerificationRechecksPackedHistoryOnUnchangedPolls(bool corruptSource)
    {
        using var source = new ReaderFixture(false, true);
        var repo = Mirror(source);
        var options = new GitFetchOptions { Prune = true, RefSpecs = ["+refs/*:refs/*"] };
        GitFetchResult Poll() => repo.Fetch("origin", Ada, options);
        Poll();
        Assert.Empty(Poll().Updates);
        Put(source, "heads/extra", source.TipId);
        Assert.Single(Poll().Updates);
        Assert.Empty(Poll().Updates);
        Put(source, "heads/extra", null);
        File.Delete(At("FETCH_HEAD"));
        Assert.Single(Poll().Updates);
        Assert.True(File.Exists(At("FETCH_HEAD")));
        Assert.Null(repo.FindReference("refs/heads/extra"));

        string folder = Path.Combine(corruptSource ? source.DirectoryPath : Target, "objects", "pack");
        string path = Assert.Single(Directory.GetFiles(folder, "*.pack"));
        var timestamp = File.GetLastWriteTimeUtc(path);
        byte[] data = File.ReadAllBytes(path);
        data[12] = 0;
        File.WriteAllBytes(path, data);
        File.SetLastWriteTimeUtc(path, timestamp);
        Assert.Empty(Poll().Updates);
        Assert.Empty(Repository.Open(Target).Fetch("origin", Ada, options).Updates);
        var strict = Repository.Open(Target, new() { FullVerification = true });
        Assert.Throws<InvalidDataException>(() => strict.Fetch("origin", Ada, options));
        Assert.Empty(Directory.GetFiles(Target, "*.lock", SearchOption.AllDirectories));
    }

    private static ObjectId AdvancePackedBranch(ReaderFixture source, string tree)
    {
        byte[] commit = System.Text.Encoding.ASCII.GetBytes(
            $"tree {tree}\nparent {source.TipId}\nauthor A <a@example.org> 1700000300 +0000\n" +
            "committer A <a@example.org> 1700000300 +0000\n\nNext\n");
        string id = source.WriteLoose("commit", commit);
        string objects = Path.Combine(source.DirectoryPath, "objects");
        PackFixture.Write(Path.Combine(objects, "pack"), false, [(id, "commit", commit)]);
        File.Delete(Path.Combine(objects, id[..2], id[2..]));
        Put(source, "heads/main", id);
        return ObjectId.Parse(id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullVerificationRequiresIntactHistoryAtPublication(bool remove)
    {
        using var source = new ReaderFixture(false, true);
        var repo = Mirror(source);
        var options = new GitFetchOptions { RefSpecs = ["+refs/heads/*:refs/heads/*"], Tags = GitFetchTags.None };
        repo.Fetch("origin", Ada, options);
        repo = Repository.Open(Target, new() { FullVerification = true });
        var previous = File.ReadAllBytes(At("FETCH_HEAD"));
        string path = Assert.Single(Directory.GetFiles(At("objects/pack"), "*.pack"));
        AdvancePackedBranch(source, source.TipTreeId);

        void Fetch() => repo.FetchLocal(repo.FindRemote("origin")!, Ada, options, default, afterPack: () =>
        {
            if (remove)
            {
                File.Delete(Path.ChangeExtension(path, ".idx"));
                File.Delete(path);
                return;
            }
            var timestamp = File.GetLastWriteTimeUtc(path);
            byte[] data = File.ReadAllBytes(path);
            data[12] = 0;
            File.WriteAllBytes(path, data);
            File.SetLastWriteTimeUtc(path, timestamp);
        });
        if (remove) Assert.Throws<GitObjectNotFoundException>(Fetch);
        else Assert.Throws<InvalidDataException>(Fetch);
        Assert.Equal(ObjectId.Parse(source.TipId), repo.FindReference("refs/heads/main")!.Id);
        Assert.Equal(previous, File.ReadAllBytes(At("FETCH_HEAD")));
        Assert.Empty(Directory.GetFiles(Target, "*.lock", SearchOption.AllDirectories));
    }

    [Fact]
    public void AdvanceSurvivesRepackAndCancellationBeforePublication()
    {
        using var source = new ReaderFixture(false, true);
        var repo = Mirror(source);
        var options = new GitFetchOptions { RefSpecs = ["+refs/heads/*:refs/heads/*"], Tags = GitFetchTags.None };
        repo.Fetch("origin", Ada, options);
        var tip = AdvancePackedBranch(source, source.TipTreeId);
        using var cancel = new CancellationTokenSource();
        var remote = repo.FindRemote("origin")!;
        Assert.Throws<OperationCanceledException>(() =>
            repo.FetchLocal(remote, Ada, options, cancel.Token, afterPack: cancel.Cancel));
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Resolve("main"));
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Resolve("FETCH_HEAD"));
        var result = repo.FetchLocal(remote, Ada, options, default, afterPack: () => Repository.Open(Target).Repack());
        Assert.Single(result.Updates);
        Assert.Equal(tip, repo.Resolve("main"));
        Assert.Empty(repo.Fetch("origin", Ada, options).Updates);
        repo.Fetch("origin", Ada, new() { Depth = 1, Tags = GitFetchTags.None });
        Assert.True(repo.IsShallow(tip));
    }

    [Fact]
    public void NewCommitCannotUseVerifiedParentAsItsTree()
    {
        using var source = new ReaderFixture(false, true);
        var repo = Mirror(source);
        var options = new GitFetchOptions { RefSpecs = ["+refs/heads/*:refs/heads/*"], Tags = GitFetchTags.None };
        repo.Fetch("origin", Ada, options);
        var invalid = AdvancePackedBranch(source, source.TipId);
        Assert.Throws<InvalidDataException>(() => repo.Fetch("origin", Ada, options));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(invalid));
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Resolve("main"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AutomaticTagsOnParentsDoNotReadHistoricalSnapshots(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Mirror(source);
        var upstream = Repository.Open(source.DirectoryPath);
        repo.Fetch("origin", Ada, new() { Tags = GitFetchTags.None });
        var parent = ObjectId.Parse(source.TaggedCommitId);
        upstream.CreateAnnotatedTag("parent", parent, Ada, "parent\n"u8);
        var id = source.BlobId;
        File.Delete(Path.Combine(source.DirectoryPath, "objects", id[..2], id[2..]));
        Assert.Equal(2, repo.Fetch("origin", Ada).ReceivedObjects);
        Assert.Equal(parent, repo.PeelTag("parent"));
        Assert.Equal(parent, repo.PeelTag("v1"));
        Assert.Empty(repo.Fetch("origin", Ada).Updates);
        Assert.Throws<GitObjectNotFoundException>(() =>
            Repository.Open(Target, new() { FullVerification = true }).Fetch("origin", Ada));
    }

    [Fact]
    public void AutomaticTagsRespectNegativeRefspecsAndLeaveExistingTagsAlone()
    {
        using var source = new ReaderFixture(false, true);
        var repo = Mirror(source);
        repo.Fetch("origin", Ada, new() { Tags = GitFetchTags.None });
        Put(source, "heads/main", source.FirstCommitId);
        Put(source, "heads/private", source.TipId);
        File.WriteAllText(Path.Combine(source.DirectoryPath, "HEAD"), "ref: refs/heads/private\n");
        Put(source, "tags/future", source.TipId);
        Put(source, "tags/excluded", source.FirstCommitId);
        var options = new GitFetchOptions
        {
            RefSpecs = ["+refs/heads/*:refs/remotes/origin/*", "^refs/heads/private", "^refs/tags/excluded"],
            Prune = true
        };
        GitFetchResult Poll() => repo.Fetch("origin", Ada, options);

        Poll();
        Assert.Empty(Poll().Updates);
        Assert.Equal(ObjectId.Parse(source.TaggedCommitId), repo.PeelTag("v1"));
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Resolve("future"));
        Assert.Null(repo.FindReference("refs/remotes/origin/private"));
        Assert.Null(repo.FindReference("refs/tags/excluded"));

        Put(source, "tags/future", source.FirstCommitId);
        Assert.Empty(Poll().Updates);
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Resolve("future"));
        Put(source, "heads/main", source.TipId);
        Assert.Single(Poll().Updates);
        Assert.Null(repo.FindReference("refs/tags/excluded"));
        Assert.Empty(Poll().Updates);
    }
}
