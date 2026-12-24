using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class IntegrationTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-integrate-");
    private string Root => _root.FullName;
    private string At(string name) => Path.Combine(Root, name);
    private void Put(string name, string text) => File.WriteAllText(At(name), text);
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IntegrationCanProveALinearForkAboveAShallowBoundary(bool rebase)
    {
        var repo = Repository.Init(Root);
        var root = Commit(repo, [], ("a", "base"));
        var fork = Commit(repo, [root], ("a", "visible"));
        var one = Commit(repo, [fork], ("a", "visible"), ("b", "first"));
        var left = Commit(repo, [one], ("a", "visible"), ("b", "last"));
        var right = Commit(repo, [fork], ("a", "incoming"));
        repo.HardReset(left, Actor);
        Put(".git/shallow", root + "\n");
        Assert.Throws<ShallowHistoryException>(() => repo.MergeBases(left, right));
        var strict = Repository.Open(Root, new() { FullVerification = true });
        Assert.Throws<ShallowHistoryException>(() => strict.Merge(right, Actor));
        Assert.Equal(left, repo.Resolve("HEAD"));

        var result = rebase ? repo.Rebase(right, Actor) : repo.Merge(right, Actor);
        Assert.Equal(GitIntegrationStatus.Committed, result.Status);
        Assert.Equal("incoming", File.ReadAllText(At("a")));
        Assert.Equal("last", File.ReadAllText(At("b")));
        var parents = repo.ReadCommit(result.Head).Parents;
        if (rebase) Assert.Equal([right], repo.ReadCommit(Assert.Single(parents)).Parents);
        else Assert.Equal([left, right], parents);
    }


    [Theory]
    [InlineData("-merge")]
    [InlineData("binary")]
    [InlineData("merge=binary")]
    public void BinaryAttributesStopIntegrationEvenForDisjointTextEdits(string policy)
    {
        var repo = Repository.Init(Root);
        ObjectId Version(ObjectId[] parents, string text) => Commit(repo, parents,
            (".gitattributes", "* merge\n"), ("dir/.gitattributes", $"[!/] {policy}\n"), ("dir/f", text));
        var root = Version([], "a\nb\nc\n");
        var left = Version([root], "A\nb\nc\n");
        var right = Version([root], "a\nb\nC\n");
        repo.HardReset(left, Actor);
        Check(repo.Merge(right, Actor), left);
        Check(repo.CherryPick(right, Actor), left);
        Check(repo.Rebase(right, Actor), left);
        var both = Version([right], "A\nb\nC\n");
        repo.HardReset(both, Actor);
        Check(repo.Revert(right, Actor), both);
        repo.Revert(right, Actor);
        Put("dir/f", "resolved\n");
        repo.Stage(new("dir/f"));
        Assert.Equal(GitIntegrationStatus.Committed, repo.ContinueIntegration(Actor).Status);
        Assert.Equal("resolved\n", File.ReadAllText(At("dir/f")));

        void Check(GitIntegrationResult result, ObjectId head)
        {
            Assert.Equal(GitConflictKind.Binary, Assert.Single(result.Conflicts).Kind);
            Assert.Equal(head, repo.Resolve("HEAD"));
            Assert.Equal([GitIndexStage.Base, GitIndexStage.Ours, GitIndexStage.Theirs],
                repo.ReadIndex().Where(e => e.Path.ToString() == "dir/f").Select(e => e.Stage));
            repo.AbortIntegration();
            Assert.Empty(repo.CompareUnstaged());
        }
    }

    [Fact]
    public void CustomDriversStopOnlyContentMergesAndInfoAttributesTakePrecedence()
    {
        var repo = Repository.Init(Root);
        repo.SetConfigValues("merge", "custom", "driver", ["false"]);
        ObjectId Version(ObjectId[] parents, string f, string g) => Commit(repo, parents,
            (".gitattributes", "* merge=custom\n"), ("f", f), ("g", g));
        var root = Version([], "base", "old");
        var left = Version([root], "ours", "old");
        var right = Version([root], "theirs", "new");
        repo.HardReset(left, Actor);
        Assert.Throws<NotSupportedException>(() => repo.Merge(right, Actor));
        Assert.Equal(left, repo.Resolve("HEAD"));
        Assert.Empty(repo.CompareStaged());
        Assert.Empty(repo.CompareUnstaged());
        Directory.CreateDirectory(At(".git/info"));
        repo.SetConfigValues("merge", null, "default", ["binary"]);
        Put(".git/info/attributes", "f !merge\n");
        Assert.Equal(GitConflictKind.Binary, Assert.Single(repo.Merge(right, Actor).Conflicts).Kind);
        repo.AbortIntegration();
        Put(".git/info/attributes", "f merge=union\n");
        Assert.Equal(GitIntegrationStatus.Committed, repo.Merge(right, Actor).Status);
        Assert.Equal("ours\ntheirs", File.ReadAllText(At("f")));
        Assert.Equal("new", File.ReadAllText(At("g")));
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void RepeatedLinesCannotHideAnOverlappingDeletion(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        const string original = "d\nb\nc\nc\nc\n", ours = "x\nb\nc\n", theirs = original + "x\n";
        var root = Commit(repo, [], ("f", original));
        var left = Commit(repo, [root], ("f", ours));
        var right = Commit(repo, [root], ("f", theirs));
        repo.HardReset(left, Actor);
        Check(repo.Merge(right, Actor));
        Check(repo.CherryPick(right, Actor));
        Check(repo.Rebase(right, Actor));
        var inverse = Commit(repo, [right], ("f", original));
        Check(repo.Revert(inverse, Actor));
        repo.Merge(right, Actor);
        Put("f", "resolved\n");
        repo.Stage(new("f"));
        Assert.Equal(GitIntegrationStatus.Committed, repo.ContinueIntegration(Actor).Status);
        Assert.Empty(repo.Status());

        void Check(GitIntegrationResult result)
        {
            Assert.Equal(GitConflictKind.Content, Assert.Single(result.Conflicts).Kind);
            Assert.Equal(left, repo.Resolve("HEAD"));
            Assert.Equal([GitIndexStage.Base, GitIndexStage.Ours, GitIndexStage.Theirs],
                repo.ReadIndex().Select(e => e.Stage));
            Assert.Contains("<<<<<<<", File.ReadAllText(At("f")));
            repo.AbortIntegration();
            Assert.Equal(ours, File.ReadAllText(At("f")));
        }
    }

    [Theory]
    [InlineData("base\n", "base\nboth\nours\n", "base\nboth\ntheirs\n", "base\nboth\nours\ntheirs\n")]
    [InlineData("base\n", "ours\n\nend\n", "theirs\n\nend\n", "ours\ntheirs\n\nend\n")]
    [InlineData("a\r\nb", "a\r\nours", "a\r\ntheirs", "a\r\nours\r\ntheirs")]
    [InlineData("a\na\n", "a\nz", "", "a\nz\n")]
    [InlineData("a\nc\na\na\na\n", "a\na\na\n", "a\na\ny\na\n", "a\na\ny\na\n")]
    public void UnionRefinesTheOverlappingLines(string original, string ours, string theirs, string expected)
    {
        var result = TextMerge.Combine(Encoding.UTF8.GetBytes(original), Encoding.UTF8.GetBytes(ours),
            Encoding.UTF8.GetBytes(theirs), default, union: true);
        Assert.False(result.Conflict);
        Assert.Equal(expected, Encoding.UTF8.GetString(result.Bytes));
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task MergeDriversAgreeWithGitOnWorkingBytesAndStages(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        ObjectId Version(ObjectId[] parents, string f, string g) => Commit(repo, parents,
            (".gitattributes", "f -merge\ng merge=union\n"), ("f", f), ("g", g));
        var root = Version([], "a\nb\nc\n", "base\n");
        var left = Version([root], "A\nb\nc\n", "base\nboth\nours\n");
        var right = Version([root], "a\nb\nC\n", "base\nboth\ntheirs\n");
        repo.HardReset(left, Actor);
        await Assert.ThrowsAsync<InvalidOperationException>(() => GitCli.RunAsync(Root, "-c", "user.name=Tester",
            "-c", "user.email=t@example.org", "merge", "--no-commit", right.ToString()));
        var stages = await GitCli.RunAsync(Root, "ls-files", "-u");
        Assert.NotEmpty(stages);
        var f = File.ReadAllBytes(At("f"));
        var g = File.ReadAllBytes(At("g"));
        await GitCli.RunAsync(Root, "merge", "--abort");
        Assert.Equal(GitConflictKind.Binary, Assert.Single(repo.Merge(right, Actor).Conflicts).Kind);
        Assert.Equal(stages, await GitCli.RunAsync(Root, "ls-files", "-u"));
        Assert.Equal(f, File.ReadAllBytes(At("f")));
        Assert.Equal(g, File.ReadAllBytes(At("g")));
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void FastForwardForcedAndDivergentMergesKeepParentOrder(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        var root = Commit(repo, [], ("a", "1\n2\n3\n"));
        repo.HardReset(root, Actor);
        var left = Commit(repo, [root], ("a", "a\n2\n3\n"));
        var right = Commit(repo, [root], ("a", "1\n2\nc\n"));
        Assert.Equal(GitIntegrationStatus.FastForwarded, repo.Merge(left, Actor, GitMergeMode.FastForwardOnly).Status);
        Assert.Equal(root, repo.Resolve("ORIG_HEAD"));
        Assert.Equal(GitIntegrationStatus.UpToDate, repo.Merge(root, Actor).Status);
        Assert.Throws<InvalidOperationException>(() => repo.Merge(right, Actor, GitMergeMode.FastForwardOnly));
        Assert.Equal(left, repo.Resolve("main"));
        var merge = repo.Merge(right, Actor, message: "merge\n"u8.ToArray());
        Assert.Equal(GitIntegrationStatus.Committed, merge.Status);
        Assert.Equal([left, right], repo.ReadCommit(merge.Head).Parents);
        Assert.Equal(left, repo.Resolve("ORIG_HEAD"));
        Assert.Equal("a\n2\nc\n", File.ReadAllText(At("a")));
        Assert.Equal("merge", repo.ReadCommit(merge.Head).Subject);
        Assert.Empty(repo.Status());
        var next = Commit(repo, [merge.Head], ("a", "ready"));
        var forced = repo.Merge(next, Actor, GitMergeMode.NoFastForward);
        Assert.Equal([merge.Head, next], repo.ReadCommit(forced.Head).Parents);
        Assert.Equal("ready", File.ReadAllText(At("a")));
        Assert.Equal(forced.Head, repo.Resolve("main"));
    }

    [Fact]
    public void ConflictsCanBeResolvedAfterReopenOrAborted()
    {
        var repo = Repository.Init(Root);
        var root = Commit(repo, [], ("f", "base\n"));
        var left = Commit(repo, [root], ("f", "one\n"));
        var right = Commit(repo, [root], ("f", "two\n"), ("added", "incoming"));
        repo.HardReset(left, Actor);
        Put("mine", "keep");
        var stop = repo.Merge(right, Actor);
        Assert.Equal(GitIntegrationStatus.Conflicts, stop.Status);
        Assert.Equal(GitConflictKind.Content, Assert.Single(stop.Conflicts).Kind);
        Assert.Equal(left, repo.Resolve("HEAD"));
        Assert.Equal([GitIndexStage.Base, GitIndexStage.Ours, GitIndexStage.Theirs],
            repo.ReadIndex().Where(e => e.Path.ToString() == "f").Select(e => e.Stage));
        Assert.Contains("<<<<<<< HEAD\none\n=======\ntwo\n>>>>>>> incoming", File.ReadAllText(At("f")));
        Assert.Throws<InvalidOperationException>(() => repo.ContinueIntegration(Actor));
        Assert.Throws<InvalidOperationException>(() => repo.Checkout("main", Actor));
        Assert.Throws<InvalidOperationException>(() => repo.SoftReset(root, Actor));
        Put("f", "abort this");
        repo.Stage(new("f"));
        Assert.Throws<InvalidOperationException>(() => repo.Commit(Author, Actor, "wrong"u8));
        Repository.Open(Root).AbortIntegration();
        Assert.Equal("one\n", File.ReadAllText(At("f")));
        Assert.Equal("keep", File.ReadAllText(At("mine")));
        Assert.False(File.Exists(At("added")));
        Assert.False(File.Exists(At(".git/MERGE_HEAD")));
        Assert.Empty(repo.Status(false));
        repo.Merge(right, Actor);
        Put("f", "both\n");
        repo.Stage(new("f"));
        var result = Repository.Open(Root).ContinueIntegration(Actor);
        Assert.Equal(GitIntegrationStatus.Committed, result.Status);
        Assert.Equal([left, right], repo.ReadCommit(result.Head).Parents);
        Assert.Equal("both\n", repo.ReadText(result.Head, new("f")));
        Assert.Equal("incoming", File.ReadAllText(At("added")));
        Assert.False(File.Exists(At(".git/lokad-integration")));
        Assert.False(File.Exists(At(".git/MERGE_MSG")));
    }

    [Fact]
    public void RejectsDirtyOrBlockedChangesWithoutMutatingTrackedFiles()
    {
        var repo = Repository.Init(Root);
        var root = Commit(repo, [], ("a", "base"));
        var target = Commit(repo, [root], ("a", "next"), ("b", "new"));
        repo.HardReset(root, Actor);
        Put("a", "local");
        Assert.Throws<GitWorktreeConflictException>(() => repo.Merge(target, Actor));
        repo.StageAll();
        Assert.Throws<GitWorktreeConflictException>(() => repo.Merge(target, Actor));
        Assert.Equal("local", File.ReadAllText(At("a")));
        repo.HardReset(root, Actor);
        Put("b", "blocked");
        Assert.Throws<GitWorktreeConflictException>(() => repo.Merge(target, Actor));
        Assert.Equal("blocked", File.ReadAllText(At("b")));
        File.Delete(At("b"));
        Put(".git/HEAD.lock", "busy");
        Assert.Throws<GitLockException>(() => repo.Merge(target, Actor));
        Assert.Throws<OperationCanceledException>(() => repo.Merge(target, Actor, cancellationToken: new(true)));
        Assert.Equal(root, repo.Resolve("main"));
        Assert.Empty(repo.Status());
        Assert.Equal("base", File.ReadAllText(At("a")));
        Assert.False(File.Exists(At(".git/index.lock")));
    }

    [Fact]
    public void CherryPickPreservesAuthorshipAndRevertRestoresTheTree()
    {
        var repo = Repository.Init(Root);
        var root = Commit(repo, [], ("a", "base"));
        var topic = Commit(repo, [root], ("a", "changed"));
        var main = Commit(repo, [root], ("a", "base"), ("b", "added"));
        repo.HardReset(main, Actor);
        var pick = repo.CherryPick(topic, Actor);
        var picked = repo.ReadCommit(pick.Head);
        Assert.Equal(Author, picked.Author);
        Assert.Equal(Actor, picked.Committer);
        Assert.Equal(main, Assert.Single(picked.Parents));
        Assert.Equal("changed", File.ReadAllText(At("a")));
        var reverted = repo.Revert(pick.Head, Actor);
        Assert.Equal(repo.ReadCommit(main).TreeId, repo.ReadCommit(reverted.Head).TreeId);
        Assert.Equal("added", File.ReadAllText(At("b")));
        var merge = repo.Merge(topic, Actor);
        Assert.Throws<ArgumentException>(() => repo.Revert(merge.Head, Actor));
        var undone = repo.Revert(merge.Head, Actor, mainline: 1);
        Assert.Equal(repo.ReadCommit(reverted.Head).TreeId, repo.ReadCommit(undone.Head).TreeId);
        Assert.Empty(repo.Status());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RebaseReportsWhetherAnyChangesSurvived(bool keepLast)
    {
        var repo = Repository.Init(Root);
        var root = Commit(repo, [], ("f", "base"));
        var upstream = Commit(repo, [root], ("f", "same"));
        var local = repo.WriteCommit(repo.ReadCommit(upstream).TreeId, [root], Author, Actor, "local"u8);
        if (keepLast) local = Commit(repo, [local], ("f", "same"), ("extra", "added"));
        repo.HardReset(local, Actor);
        var result = repo.Rebase(upstream, Actor);
        Assert.Equal(keepLast ? GitIntegrationStatus.Committed : GitIntegrationStatus.RebasedWithoutCommits, result.Status);
        Assert.Equal(upstream, keepLast ? Assert.Single(repo.ReadCommit(result.Head).Parents) : result.Head);
        Assert.Equal(result.Head, repo.Resolve("HEAD"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvingWithUpstreamContentPreservesEarlierReplayOutcome(bool replayFirst)
    {
        var repo = Repository.Init(Root);
        var root = Commit(repo, [], ("f", "base"));
        var upstream = Commit(repo, [root], ("f", "upstream"));
        var parent = replayFirst ? Commit(repo, [root], ("f", "base"), ("extra", "added")) : root;
        var local = replayFirst ? Commit(repo, [parent], ("f", "local"), ("extra", "added"))
            : Commit(repo, [parent], ("f", "local"));
        repo.HardReset(local, Actor);
        Assert.Equal(GitIntegrationStatus.Conflicts, repo.Rebase(upstream, Actor).Status);
        Put("f", "upstream");
        repo.Stage(new("f"));
        var result = Repository.Open(Root).ContinueIntegration(Actor);
        Assert.Equal(replayFirst ? GitIntegrationStatus.Committed : GitIntegrationStatus.RebasedWithoutCommits, result.Status);
        Assert.Equal(upstream, replayFirst ? Assert.Single(repo.ReadCommit(result.Head).Parents) : result.Head);
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void RebaseChecksBlobsThatOnlyExistInIntermediateTrees(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        var root = Commit(repo, [], ("a", "base"));
        var upstream = Commit(repo, [root], ("a", "base"), ("b", "new"));
        var first = Commit(repo, [root], ("a", "base"), ("temp", "transient"));
        var last = Commit(repo, [first], ("a", "local"));
        repo.HardReset(last, Actor);
        string id = repo.FindEntry(first, new("temp"))!.Value.Id.ToString();
        File.Delete(At($".git/objects/{id[..2]}/{id[2..]}"));
        foreach (bool strict in new[] { false, true })
        {
            var reader = Repository.Open(Root, new() { FullVerification = strict });
            Assert.Throws<GitObjectNotFoundException>(() => reader.Rebase(upstream, Actor));
            Assert.Equal(last, reader.Resolve("HEAD"));
            Assert.Empty(reader.Status());
        }
    }

    [Theory]
    [InlineData(GitReferenceStorage.Files)]
    [InlineData(GitReferenceStorage.Reftable)]
    public void RebaseContinuesThroughAConflictWithoutPublishingIntermediateTips(GitReferenceStorage storage)
    {
        var repo = Repository.Init(Root, new() { ReferenceStorage = storage });
        var root = Commit(repo, [], ("f", "base"));
        var upstream = Commit(repo, [root], ("f", "upstream"));
        var a = Commit(repo, [root], ("f", "base"), ("a", "first"));
        var b = Commit(repo, [a], ("f", "ours"), ("a", "first"));
        var c = Commit(repo, [b], ("f", "ours"), ("a", "first"), ("c", "last"));
        repo.HardReset(c, Actor);
        var stop = repo.Rebase(upstream, Actor);
        Assert.Equal(GitIntegrationStatus.Conflicts, stop.Status);
        Assert.Equal(c, repo.Resolve("main"));
        Assert.False(File.Exists(At("c")));
        Assert.Equal(b.ToString(), repo.ReadMarker("REBASE_HEAD"));
        repo.AbortIntegration();
        Assert.Equal("last", File.ReadAllText(At("c")));
        Assert.Equal("ours", File.ReadAllText(At("f")));
        repo.Rebase(upstream, Actor);
        Put("f", "resolved");
        repo.Stage(new("f"));
        // Losing the rebase target must not consume the next commit in the replay list.
        string file = At(".git/lokad-integration");
        string state = File.ReadAllText(file);
        File.WriteAllText(file, state.Replace($"onto {upstream}\n", ""));
        Assert.Throws<InvalidDataException>(() => Repository.Open(Root).ContinueIntegration(Actor));
        Assert.Equal(c, repo.Resolve("main"));
        File.WriteAllText(file, state);
        var result = Repository.Open(Root).ContinueIntegration(Actor);
        Assert.Equal(GitIntegrationStatus.Committed, result.Status);
        Assert.Equal(result.Head, repo.Resolve("main"));
        Assert.Equal(c, repo.Resolve("ORIG_HEAD"));
        Assert.Equal(upstream, repo.Resolve("main~3"));
        Assert.Equal("first", File.ReadAllText(At("a")));
        Assert.Equal("last", File.ReadAllText(At("c")));
        Assert.Equal("resolved", File.ReadAllText(At("f")));
        Assert.Null(repo.ReadMarker("REBASE_HEAD"));
        Assert.Empty(repo.Status());
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task GitRecognizesConflictStagesAndCanStageResolution(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        var root = Commit(repo, [], ("f", "initial"));
        var left = Commit(repo, [root], ("f", "ours"));
        var right = Commit(repo, [root], ("f", "theirs"));
        repo.HardReset(left, Actor);
        var conflict = Assert.Single(repo.Merge(right, Actor).Conflicts);
        var expected = new[] { conflict.Base, conflict.Ours, conflict.Theirs }.Select((e, i) =>
            $"100644 {e!.Value.Id} {i + 1}\tf\n");
        Assert.Equal(string.Concat(expected), Encoding.UTF8.GetString(await GitCli.RunAsync(Root, "ls-files", "-u")));
        Assert.Equal("UU f\n", Encoding.UTF8.GetString(await GitCli.RunAsync(Root, "status", "--porcelain")));
        Put("f", "agreed");
        await GitCli.RunAsync(Root, "add", "f");
        var result = repo.ContinueIntegration(Actor);
        Assert.Equal([left, right], repo.ReadCommit(result.Head).Parents);
        Assert.Empty(await GitCli.RunAsync(Root, "status", "--porcelain"));
        await GitCli.RunAsync(Root, "fsck", "--strict");
    }

    [Fact]
    public void ShallowIntegrationRequiresProofAndHonorsMergePolicy()
    {
        var repo = Repository.Init(Root);
        var root = Commit(repo, [], ("x", "root"));
        var current = Commit(repo, [root], ("x", "local"));
        var other = Commit(repo, [root], ("x", "other"));
        var next = Commit(repo, [current], ("x", "incoming"));
        repo.HardReset(current, Actor);
        Put(".git/shallow", current + "\n");
        Assert.Throws<ShallowHistoryException>(() => repo.Merge(other, Actor));
        Assert.Throws<ShallowHistoryException>(() => repo.Rebase(other, Actor));
        repo.SetConfigValues("merge", null, "verifySignatures", ["true"]);
        Assert.Throws<NotSupportedException>(() => repo.Merge(next, Actor));
        Assert.Equal(current, repo.Resolve("HEAD"));
        repo.SetConfigValues("merge", null, "verifySignatures", []);
        var result = repo.Merge(next, Actor, GitMergeMode.NoFastForward);
        Assert.Equal(GitIntegrationStatus.Committed, result.Status);
        Assert.Equal([current, next], repo.ReadCommit(result.Head).Parents);
    }
}
