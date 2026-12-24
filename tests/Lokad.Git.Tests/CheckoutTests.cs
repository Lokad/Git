using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class CheckoutTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-checkout-");
    private string Target => Path.Combine(_root.FullName, "copy");
    private string At(string name) => Path.Combine(Target, name);
    public void Dispose() => _root.DeleteFixture();

    [Fact]
    public void CheckoutExpandsWholeNewlineBlocksAndPreservesSplitCrlf()
    {
        var repo = Repository.Init(Target);
        string prefix = new string('a', 65535) + "\r\n";
        string input = prefix + new string('\n', 131072);
        string expected = prefix + new string('\n', 131072).Replace("\n", "\r\n");
        var tip = Commit(repo, [], (".gitattributes", "f text eol=crlf\n"), ("f", input));
        repo.HardReset(tip, Ada);
        Assert.Equal(expected, File.ReadAllText(At("f")));
        File.WriteAllText(At("f"), expected[..^1] + "x");
        repo.HardReset(tip, Ada);
        Assert.Equal(expected, File.ReadAllText(At("f")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CheckoutDetachedIgnoresBranchesAndTagsNamedAfterTheRequestedId(bool sha256)
    {
        using var source = new ReaderFixture(sha256, true);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var tip = ObjectId.Parse(source.TipId);
        var parent = ObjectId.Parse(source.TaggedCommitId);
        repo.CreateBranch(parent.ToString(), tip, Ada);
        repo.CreateTag(parent.ToString(), tip, Ada);
        var result = repo.Fetch("origin", Ada, new() { ExactCommit = parent, Depth = 1 });
        Assert.Equal(parent, result.FetchHead);
        Assert.Equal(tip, repo.Checkout(parent.ToString(), Ada));
        Assert.Equal("refs/heads/" + parent, repo.FindReference("HEAD")!.SymbolicTarget);
        Assert.Equal(parent, repo.CheckoutDetached(parent, Ada));
        Assert.Null(repo.FindReference("HEAD")!.SymbolicTarget);
        Assert.Equal(parent, repo.Resolve("HEAD"));
        Assert.Equal(tip, repo.FindReference("refs/heads/" + parent)!.Id);
        Assert.Equal(ReaderFixture.TaggedFileContent, File.ReadAllBytes(At(ReaderFixture.FilePath)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwitchesDetachesAndResetsTheCurrentBranch(bool sha256)
    {
        using var source = new ReaderFixture(sha256, true);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var tagged = ObjectId.Parse(source.TaggedCommitId);
        Assert.Equal(tagged, repo.Checkout("v1", Ada));
        Assert.Null(repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Equal(ReaderFixture.TaggedFileContent, File.ReadAllBytes(At(ReaderFixture.FilePath)));
        Assert.False(File.Exists(At("data.bin")));
        Assert.True(File.Exists(At("old.txt")));
        if (!OperatingSystem.IsWindows()) Assert.False(File.GetUnixFileMode(At("run.sh")).HasFlag(UnixFileMode.UserExecute));
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Checkout("main", Ada));
        Assert.Equal("refs/heads/main", repo.FindReference("HEAD")?.SymbolicTarget);
        File.WriteAllText(At("run.sh"), "dirty");
        File.Delete(At("data.bin"));
        File.WriteAllText(At("untracked"), "mine");
        Assert.Throws<InvalidOperationException>(() => repo.HardReset(tagged, Ada));
        Assert.Throws<InvalidOperationException>(() => repo.HardReset(tagged, Ada, "different"));
        Assert.Equal("dirty", File.ReadAllText(At("run.sh")));
        repo.HardReset(tagged, Ada, source.DirectoryPath);
        Assert.Equal(tagged, repo.Resolve("HEAD"));
        Assert.Equal(tagged, repo.Resolve("main"));
        Assert.Equal("refs/heads/main", repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Resolve("origin/main"));
        Assert.Equal("#!/bin/sh\nexit 0\n", File.ReadAllText(At("run.sh")));
        Assert.Equal("mine", File.ReadAllText(At("untracked")));
        Assert.Contains($"{source.TipId} {tagged}", File.ReadAllText(At(".git/logs/HEAD")));
        Assert.Contains($"{source.TipId} {tagged}", File.ReadAllText(At(".git/logs/refs/heads/main")));
        var index = WorktreeIndex.Read(At(".git/index"), repo.Format, default).Entries;
        Assert.Equal(repo.EnumerateFiles(tagged), index.Select(e => e.File));
    }

    [Fact]
    public void RefusesLocalEditsCollisionsAndRefLocksBeforeChangingAnything()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        byte[] index = File.ReadAllBytes(At(".git/index"));
        File.WriteAllText(At(ReaderFixture.FilePath), "edited");
        Assert.Equal(new GitPath(ReaderFixture.FilePath), Assert.Throws<GitWorktreeConflictException>(
            () => repo.Checkout("v1", Ada)).Path);
        Assert.Equal("edited", File.ReadAllText(At(ReaderFixture.FilePath)));
        File.WriteAllBytes(At(ReaderFixture.FilePath), ReaderFixture.FileContent);
        File.WriteAllText(At("old.txt"), "mine");
        Assert.Throws<GitWorktreeConflictException>(() => repo.Checkout("v1", Ada));
        Assert.Equal("mine", File.ReadAllText(At("old.txt")));
        File.Delete(At("old.txt"));
        File.WriteAllText(At(".git/HEAD.lock"), "busy");
        Assert.Throws<GitLockException>(() => repo.Checkout("v1", Ada));
        Assert.Equal("busy", File.ReadAllText(At(".git/HEAD.lock")));
        Assert.True(File.Exists(At("data.bin")));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Assert.Equal(source.TipId, repo.Resolve("HEAD").ToString());
        Assert.False(File.Exists(At(".git/index.lock")));
        Assert.Empty(Directory.GetDirectories(At(".git"), "checkout-*"));
    }

    [Fact]
    public void NewDirectoriesArePublishedOnlyIfStillAbsentAndReportedOnFailure()
    {
        var repo = Repository.Init(Target);
        var tip = Commit(repo, [], ("a/b/first", "one"), ("a/second", "two"), ("z", "last"));
        var error = Assert.Throws<GitWorktreeConflictException>(() => repo.ChangeWorktree(null, tip, Ada, null, default,
            _ =>
            {
                Directory.CreateDirectory(At("a"));
                File.WriteAllText(At("a/keep"), "mine");
            }));
        Assert.Equal(new GitPath("a"), error.Path);
        Assert.Equal("mine", File.ReadAllText(At("a/keep")));
        Assert.False(File.Exists(At("a/b/first")));
        Directory.Move(At("a"), At("saved"));

        var partial = Assert.Throws<GitWorktreeException>(() => repo.ChangeWorktree(null, tip, Ada, null, default,
            name => { if (name == "z") throw new IOException("injected"); }));
        Assert.Equal(["a", "a/b", "a/b/first", "a/second"], partial.ChangedPaths.Select(p => p.ToString()));
        Assert.Equal("one", File.ReadAllText(At("a/b/first")));
        Assert.Equal("two", File.ReadAllText(At("a/second")));
        Assert.False(File.Exists(At("z")));
        Assert.Empty(repo.ReadIndex());
        Assert.Null(repo.FindReference("HEAD")?.Id);
        Assert.Empty(Directory.GetDirectories(At(".git"), "checkout-*"));
    }

    [Fact]
    public void ReplacementsRecheckParentsAndReportOnlyAppliedEdits()
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], ("a", "old"), ("dir/b", "old"));
        var next = Commit(repo, [first], ("a", "new"), ("dir/b", "new"));
        repo.HardReset(first, Ada);
        var index = File.ReadAllBytes(At(".git/index"));

        var error = Assert.Throws<GitWorktreeException>(() => repo.ChangeWorktree(
            null, next, Ada, null, default, name =>
            {
                if (name == "dir/b") Directory.CreateDirectory(At("dir/.git"));
            }));

        Assert.Equal(new GitPath("a"), Assert.Single(error.ChangedPaths));
        Assert.Equal("new", File.ReadAllText(At("a")));
        Assert.Equal("old", File.ReadAllText(At("dir/b")));
        Assert.Equal(first, repo.Resolve("HEAD"));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Assert.Empty(Directory.GetDirectories(At(".git"), "checkout-*"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReplacementChecksCancellationAndReadsTheBlobBeforeUnlinking(bool cancel)
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], ("a", "old"), ("b", "old"));
        var next = Commit(repo, [first], ("a", "one"), ("b", "two"));
        repo.HardReset(first, Ada);
        var id = repo.EnumerateFiles(next).Single(e => e.Path == new GitPath("b")).Id.ToString();
        var index = File.ReadAllBytes(At(".git/index"));
        using var stop = new CancellationTokenSource();

        var failure = Assert.Throws<GitWorktreeException>(() => repo.ChangeWorktree(null, next, Ada, null,
            stop.Token, name =>
            {
                if (name != "b") return;
                if (cancel) stop.Cancel();
                else File.Delete(At($".git/objects/{id[..2]}/{id[2..]}"));
            }));

        if (cancel) Assert.IsType<OperationCanceledException>(failure.InnerException);
        else Assert.IsType<GitObjectNotFoundException>(failure.InnerException);
        Assert.Equal(new GitPath("a"), Assert.Single(failure.ChangedPaths));
        Assert.Equal("one", File.ReadAllText(At("a")));
        Assert.Equal("old", File.ReadAllText(At("b")));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Assert.Equal(first, repo.Resolve("HEAD"));
        Assert.Empty(Directory.GetFiles(At(".git"), "*.lock", SearchOption.AllDirectories));
    }

    [Fact]
    public void InterruptionsReportChangedPathsAndKeepPreviousHeadAndIndex()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        byte[] index = File.ReadAllBytes(At(".git/index"));
        int writes = 0;
        var error = Assert.Throws<GitWorktreeException>(() => repo.ChangeWorktree("v1", null, Ada, null, default,
            _ => { if (++writes == 2) throw new IOException("injected"); }));
        Assert.IsType<IOException>(error.InnerException);
        Assert.False(File.Exists(At(Assert.Single(error.ChangedPaths).ToString())));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Assert.Equal(source.TipId, repo.Resolve("HEAD").ToString());
        Assert.Empty(Directory.GetFiles(At(".git"), "*.lock", SearchOption.AllDirectories));
        repo.HardReset(ObjectId.Parse(source.TipId), Ada, source.DirectoryPath);
        Assert.True(File.Exists(At("data.bin")));
        Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(At(ReaderFixture.FilePath)));
    }

    [Fact]
    public void DirectoryTransitionsProtectUntrackedFilesAndDoNotFollowLinks()
    {
        using var source = new ReaderFixture(false, false);
        string flat = source.Tree(("100644 docs", source.TaggedBlobId));
        string id = source.Commit(flat, source.TipId, 1700000300, "flat\n");
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/flat"), id + "\n");
        var repo = Repository.Clone(source.DirectoryPath, Target);
        repo.UpdateReferences([new("refs/heads/flat", null, new(repo.Resolve("origin/flat")))], Ada, "create flat");
        File.WriteAllText(At("docs/untracked"), "mine");
        Assert.Throws<GitWorktreeConflictException>(() => repo.Checkout("flat", Ada));
        Assert.Equal("mine", File.ReadAllText(At("docs/untracked")));
        File.Delete(At("docs/untracked"));
        repo.Checkout("flat", Ada);
        Assert.Equal(ReaderFixture.TaggedFileContent, File.ReadAllBytes(At("docs")));
        repo.Checkout("main", Ada);
        Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(At(ReaderFixture.FilePath)));
        if (OperatingSystem.IsWindows()) return;
        string outside = Path.Combine(_root.FullName, "external");
        Directory.Move(At("docs"), outside);
        Directory.CreateSymbolicLink(At("docs"), outside);
        Assert.Throws<GitWorktreeConflictException>(() => repo.HardReset(ObjectId.Parse(id), Ada, source.DirectoryPath));
        Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(Path.Combine(outside, "read me.txt")));
    }

    [Fact]
    public void CarriesUnrelatedStagedAndUnstagedFiles()
    {
        using var source = new ReaderFixture(false, true);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var index = WorktreeIndex.Read(At(".git/index"), repo.Format, default).Entries;
        var added = new GitIndexEntry(new(new GitPath("added"), GitFileMode.Regular, ObjectId.Parse(source.BlobId)));
        using (var stream = File.Create(At(".git/index"))) WorktreeIndex.Write(stream, repo.Format, [added, .. index], default, 2);
        File.WriteAllText(At("added"), "staged then changed");
        File.WriteAllText(At("untracked"), "mine");
        repo.Checkout("v1", Ada);
        Assert.Equal(added, WorktreeIndex.Read(At(".git/index"), repo.Format, default).Entries[0]);
        Assert.Equal("staged then changed", File.ReadAllText(At("added")));
        Assert.Equal(added.Path, Assert.Single(repo.CompareUnstaged()).Path);
        Assert.Equal("mine", File.ReadAllText(At("untracked")));
    }

    [Fact]
    public void CheckoutMergesStagedChangesWithOrderedAdditionsAndDeletions()
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], ("a", "base"), ("b", "base"), ("d", "old"), ("z", "base"));
        var next = Commit(repo, [first], ("b", "base"), ("c", "new"), ("d", "new"), ("z", "base"));
        repo.HardReset(first, Ada);
        File.Delete(At("a"));
        File.WriteAllText(At("b"), "staged");
        File.WriteAllText(At("d"), "conflict");
        File.WriteAllText(At("z"), "staged");
        repo.StageAll();
        Assert.Throws<GitWorktreeConflictException>(() => repo.CheckoutDetached(next, Ada));
        Assert.False(File.Exists(At("c")));
        File.WriteAllText(At("d"), "new");
        repo.Stage(new GitPath("d"));
        File.WriteAllText(At("d"), "local edit");
        repo.CheckoutDetached(next, Ada);
        Assert.Equal(["b", "z"], repo.CompareStaged().Select(c => c.Path.ToString()));
        Assert.Equal("local edit", File.ReadAllText(At("d")));
        Assert.Equal("new", File.ReadAllText(At("c")));

        repo.HardReset(next, Ada);
        Assert.Empty(repo.CompareStaged());
        Assert.Equal("base", File.ReadAllText(At("b")));
        Assert.Equal("new", File.ReadAllText(At("d")));
        Assert.Equal("base", File.ReadAllText(At("z")));
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void ResetAfterCheckoutStillRequiresTheUnchangedSubtree(GitObjectFormat format)
    {
        var repo = Repository.Init(Target, new() { Format = format });
        var first = Commit(repo, [], ("dir/f", "content"), ("x", "old"));
        var next = Commit(repo, [first], ("dir/f", "content"), ("x", "new"));
        repo.HardReset(first, Ada);
        var subtree = repo.ReadTree(repo.ReadCommit(first).TreeId).Single(e => e.Mode == GitFileMode.Directory).Id;
        repo = Repository.Open(Target);
        repo.CheckoutDetached(next, Ada);
        var id = subtree.ToString();
        File.Delete(At($".git/objects/{id[..2]}/{id[2..]}"));
        File.WriteAllText(At("x"), "dirty");
        Assert.Throws<GitObjectNotFoundException>(() => repo.HardReset(next, Ada));
        Assert.Equal("dirty", File.ReadAllText(At("x")));
    }

    private (Repository Repo, ObjectId Next) LineEndingEdit(string eol)
    {
        var repo = Repository.Init(Target);
        var rules = (".gitattributes", $"f text eol={eol}\n");
        var first = Commit(repo, [], rules, ("f", "one\n"));
        var next = Commit(repo, [first], rules, ("f", "two\n"));
        repo.HardReset(first, Ada);
        File.WriteAllText(At("f"), eol == "lf" ? "one\r\n" : "one\n");
        return (repo, next);
    }

    [Theory]
    [InlineData("lf")]
    [InlineData("crlf")]
    public void CanonicalStatusDoesNotAuthorizeOverwritingLineEndingEdits(string eol)
    {
        var (repo, next) = LineEndingEdit(eol);
        string edited = File.ReadAllText(At("f"));
        Assert.Empty(repo.Status());
        Assert.Empty(repo.CompareUnstaged());
        Assert.Empty(repo.DiffUnstaged());
        Assert.Throws<GitWorktreeConflictException>(() => repo.CheckoutDetached(next, Ada));
        Assert.Throws<GitWorktreeConflictException>(() => repo.Merge(next, Ada));
        Assert.Throws<GitWorktreeConflictException>(() => repo.Remove(new("f")));
        Assert.Empty(repo.CompareStaged());
        Assert.Equal(edited, File.ReadAllText(At("f")));

        repo.Remove(new("f"), cached: true);
        Assert.Equal(GitChangeKind.Deleted, Assert.Single(repo.CompareStaged()).Kind);
        Assert.Equal(edited, File.ReadAllText(At("f")));
    }

    [GitTheory]
    [InlineData("lf")]
    [InlineData("crlf")]
    public async Task GitReportsLineEndingEditsButProducesAnEmptyDiff(string eol)
    {
        var (_, next) = LineEndingEdit(eol);
        Assert.Equal(" M f\n"u8.ToArray(), await GitCli.RunAsync(Target, "status", "--porcelain"));
        Assert.Empty(await GitCli.RunAsync(Target, "diff", "--name-only"));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            GitCli.RunAsync(Target, "checkout", "--detach", next.ToString()));
        await Assert.ThrowsAsync<InvalidOperationException>(() => GitCli.RunAsync(Target, "rm", "f"));
        Assert.True(File.Exists(At("f")));
    }

    [Fact]
    public void CheckoutReusesNamesButChecksChangedAttributesAndLinkTypes()
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], (".gitattributes", "*.txt text eol=lf\n"), ("a.txt", "old\n"));
        var next = Commit(repo, [first], (".gitattributes", "*.txt text eol=crlf\n"), ("a.txt", "new\n"));
        repo.HardReset(first, Ada);
        repo.CheckoutDetached(next, Ada);
        Assert.Equal("new\r\n", File.ReadAllText(At("a.txt")));

        var link = repo.WriteObject(GitObjectKind.Blob, "a.txt"u8);
        var tree = repo.WriteTree(repo.EnumerateFiles(next).Select(file =>
            file.Path == new GitPath(".gitattributes") ? file with { Mode = GitFileMode.SymbolicLink, Id = link } : file).ToArray());
        var unsafeTip = repo.WriteCommit(tree, [next], Author, Actor, "control link\n"u8);
        Assert.Throws<InvalidDataException>(() => repo.CheckoutDetached(unsafeTip, Ada));
        Assert.Equal(next, repo.Resolve("HEAD"));
    }

    [GitTheory]
    [InlineData(8192)]
    [InlineData(8193)]
    public async Task HardResetHonorsAnAttributeOnlyCommitAtEitherFileSize(int length)
    {
        var repo = Repository.Init(Target);
        string text = new string('x', length - 1) + "\n";
        const string attributes = ".gitattributes";
        var first = Commit(repo, [], (attributes, "f text eol=lf\n"), ("f", text));
        repo.HardReset(first, Ada);
        File.SetLastWriteTimeUtc(At("f"), DateTime.UnixEpoch.AddDays(10000));
        repo.HardReset(first, Ada);
        File.WriteAllText(At(attributes), "f text eol=crlf\n");
        // Git retains the untouched file's stat entry across this commit.
        await GitCli.RunAsync(Target, "add", attributes);
        await GitCli.RunAsync(Target, "-c", "user.name=Tester", "-c", "user.email=t@example.org",
            "commit", "-qm", "rules");
        var next = repo.Resolve("HEAD");
        Assert.Empty(repo.CompareUnstaged());
        repo.HardReset(next, Ada);
        Assert.Equal(text[..^1] + "\r\n", File.ReadAllText(At("f")));
    }

    [Theory]
    [InlineData("a\nb\n", "a\r\nb\n", "a\r\nb\r\n")]
    [InlineData("a\r\nb\n", "a\r\r\nb\r\n", "a\r\nb\r\n")]
    public void CanonicalEqualityDoesNotProveExactCrlfCheckout(string blob, string disk, string expected)
    {
        Repository.Init(Target);
        var repo = Repository.Open(Target, new() { VerifyWorktreeContent = true });
        var tip = Commit(repo, [], (".gitattributes", "f text eol=crlf\n"), ("f", blob));
        repo.HardReset(tip, Ada);
        File.WriteAllText(At("f"), disk);
        Assert.Empty(repo.CompareUnstaged());
        repo.HardReset(tip, Ada);
        Assert.Equal(expected, File.ReadAllText(At("f")));
    }

    [Theory]
    [InlineData("", "lf", "crlf")]
    [InlineData("dir/", "crlf", "lf")]
    public void AttributeEditsInvalidateOnlyFilesWhoseConversionChanges(string prefix, string from, string to)
    {
        var repo = Repository.Init(Target);
        var name = prefix + "file.txt";
        string rules = $"*.txt text eol={from}\n";
        var nested = prefix + "sub/keep.txt";
        ObjectId Version(string attributes) => Commit(repo, [], (prefix + ".gitattributes", attributes), (name, "a\n"),
            (prefix + "sub/.gitattributes", rules), (nested, "b\n"));
        bool HasStat(string path)
        {
            var stats = new Dictionary<GitTreeEntry, IndexStat>();
            WorktreeIndex.Read(At(".git/index"), repo.Format, default, stats: stats);
            return stats.Keys.Any(file => file.Path == new GitPath(path));
        }

        var first = Version(rules);
        repo.HardReset(first, Ada);
        File.SetLastWriteTimeUtc(At(name), DateTime.UnixEpoch.AddDays(10000));
        File.SetLastWriteTimeUtc(At(nested), DateTime.UnixEpoch.AddDays(10000));
        repo.HardReset(first, Ada);
        Assert.True(HasStat(name));

        repo.CheckoutDetached(Version("  # comment\r\n\n" + rules), Ada);
        Assert.True(HasStat(name));
        repo.CheckoutDetached(Version(rules + "*.unused text eol=lf\n"), Ada);
        Assert.True(HasStat(name));
        Assert.Empty(repo.CompareUnstaged());

        var changed = Version($"*.txt text eol={to}\n");
        repo.CheckoutDetached(changed, Ada);
        Assert.False(HasStat(name));
        Assert.True(HasStat(nested));
        repo.HardReset(changed, Ada);
        Assert.Equal(to == "crlf" ? "a\r\n" : "a\n", File.ReadAllText(At(name)));
    }

    [Fact]
    public void LargeIndexProbesPreservePathOrderAndSurfaceNestedRepositories()
    {
        var repo = Repository.Init(Target);
        var blob = repo.WriteObject(GitObjectKind.Blob, "data"u8);
        var entries = Enumerable.Range(0, 2048).Select(i => new GitIndexEntry(
            new(new GitPath($"dir/file{i:D4}"), GitFileMode.Regular, blob))).ToArray();
        var stats = entries.ToDictionary(e => e.File, _ => new IndexStat(DateTime.UnixEpoch.AddDays(10000), 4));
        using (var stream = File.Create(At(".git/index")))
            WorktreeIndex.Write(stream, repo.Format, entries, default, 2, stats);

        Assert.Equal(entries.Select(e => e.Path), repo.CompareUnstaged().Select(c => c.Path));
        Repository.Init(At("dir"));
        var error = Assert.Throws<GitWorktreeConflictException>(() => repo.CompareUnstaged());
        Assert.Equal(new GitPath("dir"), error.Path);
    }

    [Fact]
    public void CheckoutRechecksCaseCollisionsWhenIgnoreCaseChanges()
    {
        var repo = Repository.Init(Target);
        if (new WorktreePaths(repo).IgnoreCase) return;
        var tip = Commit(repo, [], ("A", "upper"), ("a", "lower"));
        repo.HardReset(tip, Ada);

        repo.SetConfigValues("core", null, "ignorecase", ["true"]);
        Assert.Throws<InvalidDataException>(() => repo.CompareUnstaged());
        Assert.Throws<InvalidDataException>(() => repo.Status());
        Assert.Throws<InvalidDataException>(() => repo.Clean());
        Assert.Throws<InvalidDataException>(() => repo.CheckoutDetached(tip, Ada));
        Assert.Equal("upper", File.ReadAllText(At("A")));
        Assert.Equal("lower", File.ReadAllText(At("a")));
    }

    [Fact]
    public void CheckoutPreservesLocalEditsWhenAnotherWriterStagesTheIncomingBlob()
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], ("file", "base"));
        var next = Commit(repo, [first], ("file", "next"));
        repo.HardReset(first, Ada);
        var stamp = File.GetLastWriteTimeUtc(At(".git/index"));
        File.WriteAllText(At("file"), "next");
        Repository.Open(Target).Stage(new GitPath("file"));
        File.SetLastWriteTimeUtc(At(".git/index"), stamp);
        File.WriteAllText(At("file"), "edited after staging");

        repo.CheckoutDetached(next, Ada);
        Assert.Equal("edited after staging", File.ReadAllText(At("file")));
        Assert.Empty(repo.CompareStaged());
    }

    [Fact]
    public void CheckoutChecksNewNamesAgainstUnchangedFiles()
    {
        var repo = Repository.Init(Target);
        repo.SetConfigValues("core", null, "ignorecase", ["true"]);
        var first = Commit(repo, [], ("a", "base"));
        var next = Commit(repo, [first], ("A", "other"), ("a", "base"));
        repo.HardReset(first, Ada);
        Assert.Throws<InvalidDataException>(() => repo.CheckoutDetached(next, Ada));
        Assert.Equal("base", File.ReadAllText(At("a")));
        Assert.Equal(first, repo.Resolve("HEAD"));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReusesDirtyCloneTwiceAndMatchesFreshGitCheckouts(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        foreach (var id in new[] { source.TaggedCommitId, source.TipId })
        {
            await GitCli.RunAsync(Target, "update-index", "--index-version", "4");
            File.WriteAllText(At(ReaderFixture.FilePath), "dirty");
            File.WriteAllText(At(".gitignore"), "build/\n");
            Directory.CreateDirectory(At("build"));
            File.WriteAllText(At("build/artifact"), "generated");
            repo.HardReset(repo.Resolve("HEAD"), Ada, source.DirectoryPath);
            repo.Clean(new() { Directories = true, IncludeIgnored = true, Delete = true, ExpectedOrigin = source.DirectoryPath });
            repo.Checkout(id, Ada);
            Assert.Equal(4, GitChecks.IndexVersion(At(".git/index")));
            Assert.False(Directory.Exists(At("build")));
            string fresh = Path.Combine(_root.FullName, "native-" + id);
            await GitCli.RunAsync(_root.FullName, "clone", "--no-local", "-c",
                OperatingSystem.IsWindows() ? "core.symlinks=false" : "core.symlinks=true", source.DirectoryPath, fresh);
            await GitCli.RunAsync(fresh, "checkout", "--detach", id);
            Assert.Equal(await GitCli.RunAsync(fresh, "rev-parse", "HEAD"), await GitCli.RunAsync(Target, "rev-parse", "HEAD"));
            Assert.Equal(await GitCli.RunAsync(fresh, "ls-files", "--stage", "-z"), await GitCli.RunAsync(Target, "ls-files", "--stage", "-z"));
            Assert.Empty(await GitCli.RunAsync(Target, "status", "--ignored", "--porcelain"));
            foreach (var file in repo.EnumerateFiles(ObjectId.Parse(id)))
            {
                if (file.Mode == GitFileMode.GitLink) continue;
                string name = file.Path.ToString();
                Assert.Equal(File.ReadAllBytes(Path.Combine(fresh, name)), File.ReadAllBytes(At(name)));
                if (!OperatingSystem.IsWindows())
                    Assert.Equal(File.GetUnixFileMode(Path.Combine(fresh, name)), File.GetUnixFileMode(At(name)));
            }
            await GitCli.RunAsync(Target, "fsck", "--strict");
        }
    }

    [Fact]
    public void CheckoutCarriesOnlyValidIndexStatsAndRecordsTheFilesItWrites()
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], ("a", "base"), ("b", "base"), ("c", "one"));
        var next = Commit(repo, [first], ("a", "base"), ("b", "base"), ("c", "two"));
        repo.HardReset(first, Ada);
        var stamp = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var name in new[] { "a", "b" }) File.SetLastWriteTimeUtc(At(name), stamp);
        repo.HardReset(first, Ada);
        File.WriteAllText(At("b"), "edit");
        File.SetLastWriteTimeUtc(At("b"), stamp.AddDays(1));
        repo.CheckoutDetached(next, Ada);
        // Keep the new entry outside the index timestamp race on coarse filesystems.
        File.SetLastWriteTimeUtc(At(".git/index"), File.GetLastWriteTimeUtc(At("c")).AddSeconds(2));
        var stats = new Dictionary<GitTreeEntry, IndexStat>();
        var entries = WorktreeIndex.Read(At(".git/index"), repo.Format, default, stats: stats).Entries;
        Assert.Equal(stamp, stats[entries[0].File].Modified);
        Assert.Equal(stamp, stats[entries[1].File].Modified);
        Assert.Equal(IndexStat.FromFile(At("c")), stats[entries[2].File]);
        Assert.Equal(new GitPath("b"), Assert.Single(repo.CompareUnstaged()).Path);
    }

    private (Repository Repo, ObjectId Tip) EditWithRestoredTimestamp(bool racy, bool sha256)
    {
        var repo = Repository.Init(Target, new() { Format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1 });
        var tip = Commit(repo, [], ("file", "good"));
        repo.HardReset(tip, Ada);
        var stamp = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(At("file"), stamp);
        repo.HardReset(tip, Ada);
        File.WriteAllText(At("file"), "oops");
        File.SetLastWriteTimeUtc(At("file"), stamp);
        if (racy) File.SetLastWriteTimeUtc(At(".git/index"), stamp);
        return (repo, tip);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RechecksRacyOrBackdatedFilesBeforeReplacingThem(bool racy, bool sha256)
    {
        var (repo, tip) = EditWithRestoredTimestamp(racy, sha256);
        var next = Commit(repo, [tip], ("file", "next"));
        RepositoryOptions[] modes = [new(), new() { VerifyWorktreeContent = true }, new() { FullVerification = true }];
        foreach (var options in modes)
        {
            var reader = Repository.Open(Target, options);
            Assert.Single(reader.Status());
            Assert.Single(reader.CompareUnstaged(ignoreCrAtEol: true));
            Assert.Single(reader.DiffUnstaged());
            Assert.Throws<GitWorktreeConflictException>(() => reader.CheckoutDetached(next, Ada));
            Assert.Equal("oops", File.ReadAllText(At("file")));
            Assert.Equal(tip, reader.Resolve("HEAD"));
        }
        repo.HardReset(tip, Ada);
        Assert.Equal("good", File.ReadAllText(At("file")));
        Assert.Equal(tip, repo.Resolve("HEAD"));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    [InlineData(true, false, 32768)]
    [InlineData(false, true, 32768)]
    public void RefreshRestoresUnchangedPathsWithPreciseRestoredTimestamps(bool sha256, bool verify, int padding = 0)
    {
        var source = Path.Combine(_root.FullName, "source");
        var origin = Repository.Init(source, new() { Format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1 });
        string text = new string('x', padding) + "one\n";
        var tip = Commit(origin, [], ("file", text));
        origin.HardReset(tip, Ada);
        Repository.Clone(source, Target);
        var path = At("file");
        var index = At(".git/index");
        // Put both timestamps outside the racy window without sleeping.
        var created = File.GetCreationTimeUtc(path);
        File.SetLastWriteTimeUtc(path, created.AddTicks(-created.Ticks % TimeSpan.TicksPerSecond)
            .AddSeconds(2).AddMilliseconds(123));
        var stamp = File.GetLastWriteTimeUtc(path);
        Repository.Open(Target).HardReset(tip, Ada, source);
        File.SetLastWriteTimeUtc(index, stamp.AddSeconds(2));
        var stats = new Dictionary<GitTreeEntry, IndexStat>();
        var tracked = Assert.Single(WorktreeIndex.Read(index, origin.Format, default, stats: stats).Entries);
        Assert.Equal(stamp, stats[tracked.File].Modified);
        File.WriteAllText(path, text[..^4] + "bad\n");
        File.SetLastWriteTimeUtc(path, stamp);

        var repo = Repository.Open(Target, new() { VerifyWorktreeContent = verify });
        Assert.Equal(tracked.Path, Assert.Single(repo.CompareUnstaged(ignoreCrAtEol: true)).Path);
        Assert.Single(repo.Status());
        Assert.Single(repo.DiffUnstaged());
        var next = Commit(origin, [tip], ("file", text), ("other", "two\n"));
        origin.HardReset(next, Ada);
        repo.HardReset(tip, Ada, source);
        Assert.Equal(text, File.ReadAllText(path));
        repo.Clean(new() { Delete = true, Directories = true, IncludeIgnored = true, ExpectedOrigin = source });
        repo.Fetch("origin", Ada, new() { Prune = true });
        repo.CheckoutDetached(next, Ada);
        Assert.Equal(next, repo.Resolve("HEAD"));
        Assert.Equal(System.Text.Encoding.UTF8.GetBytes(text), File.ReadAllBytes(path));
        Assert.Equal("two\n"u8.ToArray(), File.ReadAllBytes(At("other")));
        Assert.Empty(repo.CompareUnstaged());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CheckoutChecksContentBeforeDeletionOrReplacement(bool delete)
    {
        var repo = Repository.Init(Target);
        var tip = Commit(repo, [], ("file", "good"));
        var next = delete ? Commit(repo, [tip]) : Commit(repo, [tip], ("file", "next"));
        repo.HardReset(tip, Ada);
        var stamp = File.GetLastWriteTimeUtc(At("file"));
        File.SetLastWriteTimeUtc(At(".git/index"), stamp.AddSeconds(2));
        File.WriteAllText(At("file"), "oops");
        File.SetLastWriteTimeUtc(At("file"), stamp);
        Assert.Throws<GitWorktreeConflictException>(() => repo.CheckoutDetached(next, Ada));
        Assert.Equal("oops", File.ReadAllText(At("file")));
        Assert.Equal(tip, repo.Resolve("HEAD"));
    }

    [Fact]
    public void RechecksIndexBytesBeforeComparingOrCleaning()
    {
        var repo = Repository.Init(Target);
        var tip = Commit(repo, [], ("a", "base"));
        repo.HardReset(tip, Ada);
        var path = At(".git/index");
        var stamp = File.GetLastWriteTimeUtc(path);
        var bytes = File.ReadAllBytes(path);
        bytes[12] ^= 1;
        File.WriteAllBytes(path, bytes);
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.Throws<InvalidDataException>(() => repo.CompareUnstaged());
        Assert.Throws<InvalidDataException>(() => repo.Clean());

        var file = Assert.Single(repo.EnumerateFiles(tip)) with { Path = new GitPath("b") };
        using (var stream = File.Create(path))
            WorktreeIndex.Write(stream, repo.Format, [new(file)], default, 2);
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.Equal(file.Path, Assert.Single(repo.CompareUnstaged()).Path);
        Assert.Equal(new GitPath("a"), Assert.Single(repo.Clean()));

        // An unresolved path is protected from cleanup but omitted from
        // unstaged comparison. Neither scan may reuse the other's view.
        using (var stream = File.Create(path))
            WorktreeIndex.Write(stream, repo.Format, [new(file, GitIndexStage.Ours)], default, 2);
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.Equal(new GitPath("a"), Assert.Single(repo.Clean()));
        Assert.Empty(repo.CompareUnstaged());
        File.WriteAllText(At("b"), "conflict");
        Assert.Equal(new GitPath("a"), Assert.Single(repo.Clean()));
    }

    [Fact]
    public void HardResetDiscardsStagingCarriedFromADifferentHead()
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], ("a", "old"), ("b", "base"));
        var second = Commit(repo, [first], ("a", "new"), ("b", "base"));
        var third = Commit(repo, [second], ("a", "new"), ("b", "changed"));
        repo.HardReset(first, Ada);
        repo.SoftReset(second, Ada);
        repo.CheckoutDetached(third, Ada);
        Assert.Equal("old", File.ReadAllText(At("a")));
        Assert.Equal("changed", File.ReadAllText(At("b")));
        Assert.Equal(new GitPath("a"), Assert.Single(repo.CompareStaged()).Path);

        repo.HardReset(third, Ada);
        Assert.Equal("new", File.ReadAllText(At("a")));
        Assert.Empty(repo.Status());
    }

    [Fact]
    public void HardResetPreservesMatchingFilesAndChecksContentModeAndIncomingAttributes()
    {
        var repo = Repository.Init(Target);
        var first = Commit(repo, [], ("keep", "keep"), ("dirty", "good"), ("mode", "data"),
            (".gitattributes", "*.txt text eol=lf\n"), ("line.txt", "line\n"));
        repo.HardReset(first, Ada);
        var stamp = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        foreach (var name in new[] { "keep", "dirty", "line.txt" }) File.SetLastWriteTimeUtc(At(name), stamp);
        repo.HardReset(first, Ada);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(At("keep")));
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(At("line.txt")));

        File.WriteAllText(At("dirty"), "oops");
        File.SetLastWriteTimeUtc(At("dirty"), stamp);
        if (!OperatingSystem.IsWindows())
            File.SetUnixFileMode(At("mode"), File.GetUnixFileMode(At("mode")) | UnixFileMode.UserExecute);
        var second = Commit(repo, [first], ("keep", "keep"), ("dirty", "good"), ("mode", "data"),
            (".gitattributes", "*.txt text eol=crlf\n"), ("line.txt", "line\n"));
        repo.HardReset(second, Ada);
        Assert.Equal(stamp, File.GetLastWriteTimeUtc(At("keep")));
        Assert.Equal("good", File.ReadAllText(At("dirty")));
        Assert.Equal("line\r\n", File.ReadAllText(At("line.txt")));
        if (!OperatingSystem.IsWindows())
            Assert.False(File.GetUnixFileMode(At("mode")).HasFlag(UnixFileMode.UserExecute));
        Assert.Empty(repo.Status());
    }
}
