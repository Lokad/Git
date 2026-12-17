using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class CheckoutTests : IDisposable
{
    private static readonly GitIdentity Actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-checkout-");
    private string Target => Path.Combine(_root.FullName, "copy");
    private string At(string name) => Path.Combine(Target, name);
    public void Dispose() => _root.Delete(recursive: true);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void SwitchesDetachesAndResetsTheCurrentBranch(bool sha256)
    {
        using var source = new ReaderFixture(sha256, true);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var tagged = ObjectId.Parse(source.TaggedCommitId);
        Assert.Equal(tagged, repo.Checkout("v1", Actor));
        Assert.Null(repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Equal(ReaderFixture.TaggedFileContent, File.ReadAllBytes(At(ReaderFixture.FilePath)));
        Assert.False(File.Exists(At("data.bin")));
        Assert.True(File.Exists(At("old.txt")));
        if (!OperatingSystem.IsWindows()) Assert.False(File.GetUnixFileMode(At("run.sh")).HasFlag(UnixFileMode.UserExecute));
        Assert.Equal(ObjectId.Parse(source.TipId), repo.Checkout("main", Actor));
        Assert.Equal("refs/heads/main", repo.FindReference("HEAD")?.SymbolicTarget);
        File.WriteAllText(At("run.sh"), "dirty");
        File.Delete(At("data.bin"));
        File.WriteAllText(At("untracked"), "mine");
        Assert.Throws<InvalidOperationException>(() => repo.HardReset(tagged, Actor));
        Assert.Throws<InvalidOperationException>(() => repo.HardReset(tagged, Actor, "different"));
        Assert.Equal("dirty", File.ReadAllText(At("run.sh")));
        repo.HardReset(tagged, Actor, source.DirectoryPath);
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
        Assert.Equal(new GitPath(ReaderFixture.FilePath), Assert.Throws<GitCheckoutConflictException>(
            () => repo.Checkout("v1", Actor)).Path);
        Assert.Equal("edited", File.ReadAllText(At(ReaderFixture.FilePath)));
        File.WriteAllBytes(At(ReaderFixture.FilePath), ReaderFixture.FileContent);
        File.WriteAllText(At("old.txt"), "mine");
        Assert.Throws<GitCheckoutConflictException>(() => repo.Checkout("v1", Actor));
        Assert.Equal("mine", File.ReadAllText(At("old.txt")));
        File.Delete(At("old.txt"));
        File.WriteAllText(At(".git/HEAD.lock"), "busy");
        Assert.Throws<GitLockException>(() => repo.Checkout("v1", Actor));
        Assert.Equal("busy", File.ReadAllText(At(".git/HEAD.lock")));
        Assert.True(File.Exists(At("data.bin")));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Assert.Equal(source.TipId, repo.Resolve("HEAD").ToString());
        Assert.False(File.Exists(At(".git/index.lock")));
        Assert.Empty(Directory.GetDirectories(At(".git"), "checkout-*"));
    }

    [Fact]
    public void InterruptionsReportChangedPathsAndKeepPreviousHeadAndIndex()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        byte[] index = File.ReadAllBytes(At(".git/index"));
        int writes = 0;
        var error = Assert.Throws<GitWorktreeException>(() => repo.ChangeWorktree("v1", null, Actor, null, default,
            _ => { if (++writes == 2) throw new IOException("injected"); }));
        Assert.IsType<IOException>(error.InnerException);
        Assert.False(File.Exists(At(Assert.Single(error.ChangedPaths).ToString())));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Assert.Equal(source.TipId, repo.Resolve("HEAD").ToString());
        Assert.Empty(Directory.GetFiles(At(".git"), "*.lock", SearchOption.AllDirectories));
        repo.HardReset(ObjectId.Parse(source.TipId), Actor, source.DirectoryPath);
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
        repo.UpdateReferences([new("refs/heads/flat", null, new(repo.Resolve("origin/flat")))], Actor, "create flat");
        File.WriteAllText(At("docs/untracked"), "mine");
        Assert.Throws<GitCheckoutConflictException>(() => repo.Checkout("flat", Actor));
        Assert.Equal("mine", File.ReadAllText(At("docs/untracked")));
        File.Delete(At("docs/untracked"));
        repo.Checkout("flat", Actor);
        Assert.Equal(ReaderFixture.TaggedFileContent, File.ReadAllBytes(At("docs")));
        repo.Checkout("main", Actor);
        Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(At(ReaderFixture.FilePath)));
        if (OperatingSystem.IsWindows()) return;
        string outside = Path.Combine(_root.FullName, "external");
        Directory.Move(At("docs"), outside);
        Directory.CreateSymbolicLink(At("docs"), outside);
        Assert.Throws<GitCheckoutConflictException>(() => repo.HardReset(ObjectId.Parse(id), Actor, source.DirectoryPath));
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
        repo.Checkout("v1", Actor);
        Assert.Equal(added, WorktreeIndex.Read(At(".git/index"), repo.Format, default).Entries[0]);
        Assert.Equal("staged then changed", File.ReadAllText(At("added")));
        Assert.Equal("mine", File.ReadAllText(At("untracked")));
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
            repo.HardReset(repo.Resolve("HEAD"), Actor, source.DirectoryPath);
            repo.Clean(new() { Directories = true, IncludeIgnored = true, Delete = true, ExpectedOrigin = source.DirectoryPath });
            repo.Checkout(id, Actor);
            Assert.Equal(4, WorktreeIndexTests.Version(At(".git/index")));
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
}
