using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class CleanTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-clean-");
    private string Target => Path.Combine(_root.FullName, "copy");
    private string At(string name) => Path.Combine(Target, name);
    public void Dispose() => _root.DeleteFixture();

    private void Dirty()
    {
        Directory.CreateDirectory(At("temp/nested"));
        Directory.CreateDirectory(At("build"));
        Directory.CreateDirectory(At(".git/info"));
        File.WriteAllText(At(".gitignore"), "*.log\n!save.log\nbuild/\ntemp/***/skip.*\n/only-here\n");
        File.WriteAllText(At(".git/info/exclude"), "*.dat\n");
        File.WriteAllText(At("docs/.gitignore"), "!keep.log\ncache[0-9]\n");
        foreach (var name in new[] { "only-here", "ordinary", "ignore.log", "save.log", "file.dat", "build/file",
            "docs/cache1", "docs/only-here", "docs/keep.log", "temp/skip.bin", "temp/nested/skip.bin", "temp/nested/normal", "module/data" })
            File.WriteAllText(At(name), "data");
        File.WriteAllText(At(ReaderFixture.FilePath), "edited");
    }

    [GitTheory]
    [InlineData("keys/[^/]*.key", "keys/private.key")]
    [InlineData("keys/**/[!/]ecret.key", "keys/sub/secret.key")]
    public async Task CleanAndStageProtectTheSameKeysAsGit(string rule, string name)
    {
        var repo = Repository.Init(Target);
        File.WriteAllText(At(".gitignore"), rule + "\n");
        repo.Stage(new(".gitignore"));
        Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
        File.WriteAllText(At(name), "keep");
        await GitCli.RunAsync(Target, "check-ignore", name);
        await GitCli.RunAsync(Target, "clean", "-fd");
        Assert.Empty(repo.Clean(new() { Directories = true }));
        Assert.Empty(repo.Clean(new() { Directories = true, Delete = true }));
        Assert.Equal("keep", File.ReadAllText(At(name)));
        repo.StageAll();
        Assert.Equal(".gitignore", Assert.Single(repo.ReadIndex()).Path.ToString());
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void IgnoredPathsSurviveCleanAndStaging(GitObjectFormat format)
    {
        var repo = Repository.Init(Target, new() { Format = format });
        repo.SetConfigValues("core", null, "ignorecase", ["true"]);
        File.WriteAllText(At(".gitignore"), "foo/***/bar\n!foo/keep/bar\nfoo/x***y/baz\n" +
            "foo\\/secret\n[[:upper:]]*.key\n!public.key\n[A-z].dat\n[A-Z].bin\n" +
            "keys/**/[^/]*.pem\n[a-Z].bak\n*.token\0note\n*.safe\n!*.safe\r!*.txt\n");
        repo.Stage(new(".gitignore"));
        string[] ignored = ["foo/bar", "foo/a/bar", "foo/a/b/bar", "foo/xy/baz", "foo/secret", "X.key", "_.dat", "z.bin",
            "keys/private.pem", "keys/sub/private.pem", "a.bak", "local.token", "local.safe"];
        string[] visible = ["1.key", "_.bin", "foo/keep/bar", "foo/x/y/baz", "public.key"];
        foreach (var name in ignored.Concat(visible))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(At(name))!);
            File.WriteAllText(At(name), "data");
        }
        Assert.Equal(visible, repo.Status().Where(e => e.Untracked).Select(e => e.Path.ToString()));
        var preview = repo.Clean(new() { Directories = true });
        Assert.Equal(visible, preview.Select(p => p.ToString()).Where(p => File.Exists(At(p))));
        Assert.Equal(preview, repo.Clean(new() { Directories = true, Delete = true }));
        Assert.All(visible, name => Assert.False(File.Exists(At(name))));
        Assert.All(ignored, name => Assert.Equal("data", File.ReadAllText(At(name))));

        repo.StageAll();
        Assert.Equal(".gitignore", Assert.Single(repo.ReadIndex()).Path.ToString());
        var all = repo.Clean(new() { Directories = true, IncludeIgnored = true });
        Assert.All(ignored, name => Assert.Contains(new GitPath(name), all));
        repo.StageAll(force: true);
        Assert.Equal(ignored.Order(StringComparer.Ordinal), repo.ReadIndex().Skip(1).Select(e => e.Path.ToString()));
    }

    [Fact]
    public void DeletionDirectoriesAndIgnoredPathsRequireIndependentOptIns()
    {
        using var source = new ReaderFixture(true, true);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        Dirty();
        var ordinary = repo.Clean().Select(p => p.ToString()).Order(StringComparer.Ordinal);
        Assert.Equal([".gitignore", "docs/.gitignore", "docs/keep.log", "docs/only-here", "ordinary", "save.log"], ordinary);
        Assert.True(File.Exists(At("ordinary")));
        var preview = repo.Clean(new() { Directories = true });
        Assert.Contains(new GitPath("temp/nested/normal"), preview);
        Assert.DoesNotContain(new GitPath("temp/nested"), preview);
        var removed = repo.Clean(new() { Delete = true, Directories = true, ExpectedOrigin = source.DirectoryPath });
        Assert.Equal(preview, removed);
        Assert.True(File.Exists(At("ignore.log")));
        Assert.True(File.Exists(At("temp/nested/skip.bin")));
        Assert.False(File.Exists(At("temp/nested/normal")));
        repo.Clean(new() { Delete = true, IncludeIgnored = true, ExpectedOrigin = source.DirectoryPath });
        Assert.False(File.Exists(At("ignore.log")));
        Assert.True(Directory.Exists(At("build")));
        repo.Clean(new() { Delete = true, Directories = true, IncludeIgnored = true, ExpectedOrigin = source.DirectoryPath });
        Assert.False(Directory.Exists(At("build")));
        Assert.True(File.Exists(At("module/data")));
        Assert.Equal("edited", File.ReadAllText(At(ReaderFixture.FilePath)));
        Assert.Empty(repo.Clean(new() { Directories = true, IncludeIgnored = true }));
    }

    [Fact]
    public void ProtectsNestedRepositoriesGitlinksAndSymlinkTargets()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var nested = Repository.Init(At("sub/repo"));
        var bare = Repository.Init(At("sub/bare"), new() { Bare = true });
        File.WriteAllText(At("module/local"), "keep");
        if (!OperatingSystem.IsWindows()) Directory.CreateSymbolicLink(At("alias"), source.DirectoryPath);
        var removed = repo.Clean(new() { Delete = true, Directories = true, IncludeIgnored = true, ExpectedOrigin = source.DirectoryPath });
        Assert.Equal(OperatingSystem.IsWindows() ? Array.Empty<GitPath>() : [new GitPath("alias")], removed);
        Assert.Equal(nested.GitDirectory, Repository.Open(At("sub/repo")).GitDirectory);
        Assert.Equal(bare.GitDirectory, Repository.Open(At("sub/bare")).GitDirectory);
        Assert.Equal("keep", File.ReadAllText(At("module/local")));
        Assert.Equal(source.TipId, Repository.Open(source.DirectoryPath).Resolve("HEAD").ToString());
    }

    [Fact]
    public void RereadsOriginAndLeavesEveryPathIntactOnFailure()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        Dirty();
        GitCleanOptions options = new() { Delete = true, Directories = true, IncludeIgnored = true, ExpectedOrigin = source.DirectoryPath };
        var original = repo.Clean(new() { Directories = true, IncludeIgnored = true });
        Assert.Throws<InvalidOperationException>(() => repo.Clean(new() { Delete = true }));
        Assert.Throws<OperationCanceledException>(() => repo.Clean(options, new(true)));
        File.WriteAllText(At(".git/index.lock"), "busy");
        Assert.Throws<GitLockException>(() => repo.Clean(options));
        Assert.Equal("busy", File.ReadAllText(At(".git/index.lock")));
        File.Delete(At(".git/index.lock"));
        Repository.Open(Target).SetRemoteUrls("origin", ["file:///other"]);
        Assert.Throws<InvalidOperationException>(() => repo.Clean(options));
        Assert.Equal(original, repo.Clean(new() { Directories = true, IncludeIgnored = true }));
        Assert.False(File.Exists(At(".git/config.lock")));
    }

    [GitTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SelectionMatchesGit(bool directories, bool ignored)
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        repo.SetConfigValues("core", null, "ignorecase", ["true"]);
        Dirty();
        File.AppendAllText(At("docs/.gitignore"), "sub\\/secret\n[[:upper:]]*.key\n!public.key\n[A-z].dat\n");
        Directory.CreateDirectory(At("docs/sub"));
        foreach (var name in new[] { "sub/secret", "X.key", "1.key", "public.key", "_.dat" })
            File.WriteAllText(At("docs/" + name), "data");
        var expected = repo.Clean(new() { Directories = directories, IncludeIgnored = ignored });
        string[] files = Directory.GetFiles(Target, "*", SearchOption.AllDirectories)
            .Where(s => !s.StartsWith(At(".git") + Path.DirectorySeparatorChar, StringComparison.Ordinal)).ToArray();
        await GitCli.RunAsync(Target, "clean", ignored ? "-dfx" : directories ? "-df" : "-f");
        foreach (string file in files)
        {
            var name = new GitPath(Path.GetRelativePath(Target, file).Replace(Path.DirectorySeparatorChar, '/'));
            Assert.Equal(expected.Contains(name), !File.Exists(file));
        }
    }

    [Fact]
    public void ResetAndCleanProtectDirectoriesReplacingTrackedFiles()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var tip = ObjectId.Parse(source.TipId);
        string file = ReaderFixture.FilePath;
        File.Delete(At(file));
        Directory.CreateDirectory(At(file));
        File.WriteAllText(At(file + "/keep"), "mine");
        var index = File.ReadAllBytes(At(".git/index"));

        var error = Assert.Throws<GitWorktreeConflictException>(() => repo.HardReset(tip, TestCommits.Ada, source.DirectoryPath));
        Assert.Equal(new GitPath(file), error.Path);
        Assert.Empty(repo.Clean(new() { Directories = true, IncludeIgnored = true, Delete = true,
            ExpectedOrigin = source.DirectoryPath }));
        Assert.Equal(index, File.ReadAllBytes(At(".git/index")));
        Directory.Move(At(file), Path.Combine(_root.FullName, "saved"));
        repo.HardReset(tip, TestCommits.Ada, source.DirectoryPath);
        Assert.True(File.Exists(At(file)));
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_root.FullName, "saved", "keep")));
    }

    [Fact]
    public void HardResetNeedsExplicitCleanupOfAnUntrackedObstruction()
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        var target = repo.ResolveCommit("v1");
        File.WriteAllText(At("old.txt"), "mine");
        Directory.CreateDirectory(At(".git/info"));
        File.WriteAllText(At(".git/info/exclude"), "ignored/\n");
        Directory.CreateDirectory(At("ignored"));
        File.WriteAllText(At("ignored/file"), "mine");
        Repository.Init(At("nested"));
        var error = Assert.Throws<GitWorktreeConflictException>(() => repo.HardReset(target, TestCommits.Ada, source.DirectoryPath));
        Assert.Equal(new GitPath("old.txt"), error.Path);
        Assert.Equal("mine", File.ReadAllText(At("old.txt")));
        Assert.Equal(source.TipId, repo.Resolve("HEAD").ToString());
        var preview = repo.Clean(new() { Directories = true });
        Assert.Equal(new GitPath("old.txt"), Assert.Single(preview));
        Assert.Equal(preview, repo.Clean(new() { Directories = true, Delete = true, ExpectedOrigin = source.DirectoryPath }));
        repo.HardReset(target, TestCommits.Ada, source.DirectoryPath);
        Assert.Equal(target, repo.Resolve("HEAD"));
        Assert.Equal("mine", File.ReadAllText(At("ignored/file")));
        Assert.True(File.Exists(At("nested/.git/HEAD")));
    }
}
