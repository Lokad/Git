using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class PathEditTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-edit-");
    private string Root => _root.FullName;
    private string At(string name) => Path.Combine(Root, name);
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MovesDirtyFileAndRestoresEachSideSeparately(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Repository.Clone(source.DirectoryPath, Root);
        var old = new GitPath(ReaderFixture.FilePath);
        var moved = new GitPath("moved");
        File.WriteAllText(At(old.ToString()), "dirty");
        var conflict = Assert.Throws<GitWorktreeConflictException>(() => repo.Move(old, new("data.bin")));
        Assert.Equal(new GitPath("data.bin"), conflict.Path);
        Assert.Contains("data.bin", conflict.Message);
        Assert.Throws<GitWorktreeConflictException>(() => repo.Remove(old, expectedOrigin: source.DirectoryPath));
        repo.Move(old, moved);
        Assert.Equal("dirty", File.ReadAllText(At("moved")));
        Assert.Equal(2, repo.CompareStaged().Count);
        Assert.Equal(moved, Assert.Single(repo.CompareUnstaged()).Path);
        Assert.Throws<InvalidOperationException>(() => repo.Restore(moved));
        Assert.Throws<GitWorktreeConflictException>(() => repo.Remove(moved, cached: true));
        repo.Restore(moved, expectedOrigin: source.DirectoryPath);
        Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(At("moved")));
        repo.Remove(moved, cached: true);
        repo.Restore(old, staged: true);
        Assert.Empty(repo.CompareStaged());
        repo.Restore(old, expectedOrigin: source.DirectoryPath);
        Assert.Empty(repo.CompareUnstaged());
        Assert.True(Assert.Single(repo.Status()).Untracked);
        repo.Remove(old, expectedOrigin: source.DirectoryPath);
        Assert.False(File.Exists(At(old.ToString())));
        Assert.Equal(GitChangeKind.Deleted, Assert.Single(repo.CompareStaged()).Kind);
    }

    [Fact]
    public void FailedResetPreservesRefsAndIndexAndSupportsDetachedHead()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Root);
        var id = repo.Checkout("v1", Ada);
        var tip = repo.ResolveCommit("main");
        byte[] index = File.ReadAllBytes(At(".git/index"));
        File.WriteAllText(At(".git/HEAD.lock"), "busy");
        Assert.Throws<GitLockException>(() => repo.MixedReset(tip, Ada));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Assert.Equal(id, repo.Resolve("HEAD"));
        Assert.False(File.Exists(At(".git/ORIG_HEAD")));
        File.Delete(At(".git/HEAD.lock"));
        repo.SoftReset(tip, Ada);
        Assert.Equal(id, repo.Resolve("ORIG_HEAD"));
        Assert.Null(repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Equal(tip, repo.Resolve("HEAD"));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ResetsMatchGitWithoutTouchingDisk(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Repository.Clone(source.DirectoryPath, Root);
        var tip = repo.ResolveCommit("main");
        var target = repo.ResolveCommit("v1");
        File.WriteAllText(At("run.sh"), "dirty");
        repo.SoftReset(target, Ada);
        Assert.Equal(tip, repo.Resolve("ORIG_HEAD"));
        Assert.Equal(target, repo.Resolve("main"));
        Assert.Equal(repo.EnumerateFiles(tip), repo.ReadIndex().Select(e => e.File));
        Assert.NotEmpty(await GitCli.RunAsync(Root, "diff", "--cached", "--name-only"));
        repo.MixedReset(target, Ada);
        Assert.Equal(repo.EnumerateFiles(target), repo.ReadIndex().Select(e => e.File));
        Assert.Empty(await GitCli.RunAsync(Root, "diff", "--cached", "--name-only"));
        Assert.Equal("dirty", File.ReadAllText(At("run.sh")));
        await GitCli.RunAsync(Root, "read-tree", tip.ToString());
        repo.HardReset(tip, Ada, source.DirectoryPath);
        Assert.Equal(target, repo.Resolve("ORIG_HEAD"));
        Assert.Empty(await GitCli.RunAsync(Root, "status", "--porcelain"));
        await GitCli.RunAsync(Root, "fsck", "--strict");
    }

    [Fact]
    public void RestoreReadsOnlyIndexedAttributesAboveTheRequestedPath()
    {
        var repo = Repository.Init(Root);
        var tree = repo.WriteTree([
            new(new("x"), GitFileMode.Regular, repo.WriteObject(GitObjectKind.Blob, "head\n"u8)),
            new(new(".gitattributes"), GitFileMode.Regular, repo.WriteObject(GitObjectKind.Blob, "x text eol=crlf\n"u8)),
            new(new("other/.gitattributes"), GitFileMode.Regular, repo.WriteObject(GitObjectKind.Blob, [255]))
        ]);
        repo.MixedReset(repo.WriteCommit(tree, [], Author, Actor, "attributes"u8), Actor);
        File.WriteAllText(At(".gitattributes"), "x -text\n");
        repo.Restore(new("x"));
        Assert.Equal("head\r\n", File.ReadAllText(At("x")));
    }

    [Fact]
    public void StagedRestoreReplacesWholeSubtreeAndPreservesWorkingFileAndSibling()
    {
        var repo = Repository.Init(Root);
        var file = Commit(repo, [], ("x", "file"), ("xy", "sibling"));
        var dir = Commit(repo, [file], ("x/a", "a"), ("x/n/b", "b"));
        repo.HardReset(file, Actor);
        repo.SoftReset(dir, Actor);
        repo.Restore(new("x"), staged: true);
        Assert.Equal(["x/a", "x/n/b", "xy"], repo.ReadIndex().Select(e => e.Path.ToString()));
        Assert.Equal("file", File.ReadAllText(At("x")));
        repo.SoftReset(file, Actor);
        repo.Restore(new("x"), staged: true);
        Assert.Empty(repo.CompareStaged());
        Assert.Equal("file", File.ReadAllText(At("x")));
    }
}
