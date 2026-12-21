using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class InitTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-init-");
    private string Target => Path.Combine(_root.FullName, "project");

    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(true, GitObjectFormat.Sha1)]
    [InlineData(false, GitObjectFormat.Sha1)]
    [InlineData(true, GitObjectFormat.Sha256)]
    [InlineData(false, GitObjectFormat.Sha256)]
    public void CreatesUnbornHeadAndLeavesExistingWorkingFilesAlone(bool bare, GitObjectFormat format)
    {
        Directory.CreateDirectory(Target);
        var file = Path.Combine(Target, "notes");
        if (!bare) File.WriteAllText(file, "keep");
        var options = new RepositoryInitOptions { Bare = bare, Format = format, InitialBranch = "topic/été" };
        var repo = Repository.Init(Target, options);
        Assert.Equal(bare, repo.IsBare);
        Assert.Equal(format, repo.Format);
        Assert.Equal(bare ? null : Target, repo.WorkingDirectory);
        Assert.Equal(bare ? Target : Path.Combine(Target, ".git"), repo.CommonDirectory);
        Assert.Equal(new GitReference("HEAD", null, "refs/heads/topic/été"), repo.FindReference("HEAD"));
        Assert.Empty(repo.EnumerateReferences());
        Assert.Throws<IOException>(() => Repository.Init(Target, options));
        Assert.Equal(repo.FindReference("HEAD"), Repository.Open(Target).FindReference("HEAD"));
        Assert.Empty(Directory.GetFiles(repo.CommonDirectory, "*.lock"));
        if (!bare) Assert.Equal("keep", File.ReadAllText(file));
    }

    [Theory]
    [InlineData("")]
    [InlineData("HEAD")]
    [InlineData("-x")]
    [InlineData("a.lock/b")]
    [InlineData("../bad")]
    [InlineData("bad\nname")]
    public void RejectsInvalidBranchesBeforeCreatingFiles(string name)
    {
        Assert.Throws<ArgumentException>(() => Repository.Init(Target, new() { InitialBranch = name }));
        Assert.False(Directory.Exists(Target));
    }

    [Fact]
    public void DoesNotTouchExistingStorageOrUnownedLocks()
    {
        Directory.CreateDirectory(Target);
        var path = Path.Combine(Target, "config.lock");
        File.WriteAllText(path, "another writer");
        var options = new RepositoryInitOptions { Bare = true };
        Assert.Throws<GitLockException>(() => Repository.Init(Target, options));
        Assert.Equal("another writer", File.ReadAllText(path));
        File.Move(path, Path.Combine(Target, "HEAD.lock"));
        Assert.Throws<IOException>(() => Repository.Init(Target, options));
        Assert.False(File.Exists(path));
        Assert.Equal("another writer", File.ReadAllText(Path.Combine(Target, "HEAD.lock")));
    }

    [Fact]
    public async Task OnlyOneConcurrentInitializerPublishesItsHead()
    {
        async Task<string?> Attempt(string branch)
        {
            await Task.Yield();
            try
            {
                Repository.Init(Target, new() { InitialBranch = branch });
                return branch;
            }
            catch (IOException) { return null; }
        }

        var outcomes = await Task.WhenAll(Attempt("first"), Attempt("second"));
        var winner = Assert.Single(outcomes.OfType<string>());
        var repo = Repository.Open(Target);
        Assert.Equal("refs/heads/" + winner, repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Empty(Directory.GetFiles(repo.GitDirectory, "*.lock"));
    }

    [Fact]
    public void RefusesMetadataLinksAndGitfiles()
    {
        Directory.CreateDirectory(Target);
        var dotGit = Path.Combine(Target, ".git");
        File.WriteAllText(dotGit, "gitdir: ../other\n");
        Assert.ThrowsAny<IOException>(() => Repository.Init(Target));
        Assert.Equal("gitdir: ../other\n", File.ReadAllText(dotGit));
        if (OperatingSystem.IsWindows()) return;
        File.Delete(dotGit);
        var other = Directory.CreateDirectory(Path.Combine(_root.FullName, "other"));
        Directory.CreateSymbolicLink(dotGit, other.FullName);
        Assert.Throws<NotSupportedException>(() => Repository.Init(Target));
        Assert.Empty(other.GetFileSystemInfos());
    }

    [Fact]
    public void AbortedFileAndFailedRenameLeaveDestinationAndSubsequentWritersIntact()
    {
        File.WriteAllText(Target, "original");
        using (var file = new GitLockFile(Target))
        {
            file.Content.Write("partial"u8);
            Assert.Throws<GitLockException>(() => new GitLockFile(Target));
        }
        using (var file = new GitLockFile(Target))
        {
            file.Content.Write("new"u8);
            Assert.Throws<IOException>(() => file.Commit(overwrite: false));
        }
        Assert.Equal("original", File.ReadAllText(Target));
        var published = new GitLockFile(Target);
        published.Content.Write("new"u8);
        published.Commit(overwrite: true);
        File.WriteAllText(Target + ".lock", "another writer");
        published.Dispose();
        Assert.Equal("new", File.ReadAllText(Target));
        Assert.Equal("another writer", File.ReadAllText(Target + ".lock"));
    }

    [GitTheory]
    [InlineData(true, GitObjectFormat.Sha1)]
    [InlineData(false, GitObjectFormat.Sha1)]
    [InlineData(true, GitObjectFormat.Sha256)]
    [InlineData(false, GitObjectFormat.Sha256)]
    public async Task GitRecognizesNewRepositories(bool bare, GitObjectFormat format)
    {
        Repository.Init(Target, new() { Bare = bare, Format = format, InitialBranch = "trunk" });
        var result = await Fixtures.GitCli.RunAsync(Target, "rev-parse", "--is-bare-repository", "--show-object-format");
        Assert.Equal($"{bare.ToString().ToLowerInvariant()}\n{format.ToString().ToLowerInvariant()}\n",
            Encoding.ASCII.GetString(result));
        Assert.Equal("refs/heads/trunk\n", Encoding.ASCII.GetString(await Fixtures.GitCli.RunAsync(Target, "symbolic-ref", "HEAD")));
        await Fixtures.GitCli.RunAsync(Target, "fsck", "--strict");
    }
}
