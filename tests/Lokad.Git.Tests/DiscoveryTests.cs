namespace Lokad.Git.Tests;

public sealed class DiscoveryTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("lokad-git-layout-").FullName;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private string CreateStore(string relative, bool bare)
    {
        var path = Path.GetFullPath(Path.Combine(_root, relative));
        Directory.CreateDirectory(Path.Combine(path, "refs", "heads"));
        Directory.CreateDirectory(Path.Combine(path, "objects"));
        File.WriteAllText(Path.Combine(path, "HEAD"), "ref: refs/heads/main\n");
        File.WriteAllText(Path.Combine(path, "config"), $"[core]\nbare = {bare}\n");
        return path;
    }

    [Fact]
    public void FindsWorktreeFromNestedDirectoryOrGitDirectory()
    {
        var git = CreateStore(".git", false);
        var nested = Directory.CreateDirectory(Path.Combine(_root, "src", "tests"));
        foreach (var path in new[] { _root, nested.FullName, git, Path.Combine(git, "objects") })
        {
            var layout = RepositoryLayout.Open(path);
            Assert.Equal(git, layout.GitDirectory);
            Assert.Equal(git, layout.CommonDirectory);
            Assert.Equal(_root, layout.WorkingDirectory);
            Assert.False(layout.IsBare);
        }
    }

    [Fact]
    public void DiscoveryDoesNotAscendFromMissingPathsOrOrdinaryFiles()
    {
        CreateStore(".git", false);
        var path = Path.Combine(_root, "child");
        Assert.Throws<DirectoryNotFoundException>(() => RepositoryLayout.Open(path));
        File.WriteAllText(path, "ordinary file");
        Assert.Throws<InvalidDataException>(() => RepositoryLayout.Open(path));
    }

    [Fact]
    public void GitfilePathIsRelativeToItsContainingDirectory()
    {
        var git = CreateStore("store with spaces", false);
        var checkout = Directory.CreateDirectory(Path.Combine(_root, "checkout")).FullName;
        var file = Path.Combine(checkout, ".git");
        File.WriteAllText(file, "gitdir: ../store with spaces\r\n");
        foreach (var path in new[] { checkout, file })
        {
            var layout = RepositoryLayout.Open(path);
            Assert.Equal(git, layout.GitDirectory);
            Assert.Equal(checkout, layout.WorkingDirectory);
        }
        File.AppendAllText(Path.Combine(git, "config"), "worktree = ../checkout\n");
        Assert.Equal(checkout, RepositoryLayout.Open(git).WorkingDirectory);
    }

    [Fact]
    public void WorktreeOperationsRejectRedirectedOrMissingGitfiles()
    {
        CreateStore("store", false);
        CreateStore("other", false);
        string file = Path.Combine(Directory.CreateDirectory(Path.Combine(_root, "checkout")).FullName, ".git");
        File.WriteAllText(file, "gitdir: ../store\n");
        var repo = Repository.Open(Path.GetDirectoryName(file)!);
        Assert.Empty(repo.Status());
        File.WriteAllText(file, "gitdir: ../other\n");
        Assert.Throws<NotSupportedException>(() => repo.Status());
        File.Delete(file);
        Assert.Throws<NotSupportedException>(() => repo.Status());
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateSymbolicLink(file, "../store");
        Assert.Throws<NotSupportedException>(() => repo.Status());
    }

    [Fact]
    public void LinkedCheckoutKeepsItsOwnHeadAndPrivateRefsButUsesCommonObjectsAndShallowFile()
    {
        const string tip = "1234567890123456789012345678901234567890";
        var bare = CreateStore("bare", true);
        File.WriteAllText(Path.Combine(bare, "refs", "heads", "topic"), tip + "\n");
        File.WriteAllText(Path.Combine(bare, "shallow"), tip + "\n");
        Directory.CreateDirectory(Path.Combine(bare, "refs", "bisect"));
        File.WriteAllText(Path.Combine(bare, "refs", "bisect", "bad"), tip + "\n");

        var git = Directory.CreateDirectory(Path.Combine(bare, "worktrees", "one")).FullName;
        var checkout = Directory.CreateDirectory(Path.Combine(_root, "checkout")).FullName;
        File.WriteAllText(Path.Combine(checkout, ".git"), $"gitdir: {git}\n");
        File.WriteAllText(Path.Combine(git, "gitdir"), "../../../checkout/.git\n");
        File.WriteAllText(Path.Combine(git, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(git, "HEAD"), "ref: refs/heads/topic\n");
        Directory.CreateDirectory(Path.Combine(git, "refs", "worktree", "local"));
        File.WriteAllText(Path.Combine(git, "refs", "worktree", "pin"), tip + "\n");
        File.WriteAllText(Path.Combine(git, "refs", "worktree", "local", "pin"), tip + "\n");

        Assert.True(RepositoryLayout.Open(bare).IsBare);
        foreach (var path in new[] { checkout, git })
        {
            var layout = RepositoryLayout.Open(path);
            Assert.Equal(git, layout.GitDirectory);
            Assert.Equal(bare, layout.CommonDirectory);
            Assert.Equal(checkout, layout.WorkingDirectory);
            Assert.False(layout.IsBare);
            var refs = new RefStore(layout);
            Assert.Equal(ObjectId.Parse(tip), refs.Resolve("HEAD")?.Id);
            Assert.True(refs.IsShallow(ObjectId.Parse(tip)));
            Assert.Null(refs.Resolve("refs/bisect/bad"));
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(ObjectId.Parse(tip), refs.Resolve("refs/worktree/local/pin")?.Id);
                Assert.Equal(ObjectId.Parse(tip), refs.Resolve("worktree/local/pin")?.Id);
                Assert.Null(refs.Resolve("bisect/bad"));
            }
            Assert.Equal(["refs/heads/topic", "refs/worktree/local/pin", "refs/worktree/pin"],
                refs.Enumerate().Select(r => r.Name));
        }
    }

    [Theory]
    [InlineData("gitdir: ")]
    [InlineData("bad pointer")]
    [InlineData("gitdir: dir\nsecond")]
    [InlineData("gitdir: missing")]
    public void MalformedGitfileStopsDiscoveryBeforeParent(string bad)
    {
        CreateStore(".git", false);
        var nested = Directory.CreateDirectory(Path.Combine(_root, "nested")).FullName;
        File.WriteAllText(Path.Combine(nested, ".git"), bad);
        Assert.Throws<InvalidDataException>(() => RepositoryLayout.Open(nested));
    }
}
