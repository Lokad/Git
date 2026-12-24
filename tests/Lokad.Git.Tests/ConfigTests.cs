using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class ConfigTests
{
    [Theory]
    [InlineData("none", false, false)]
    [InlineData("all", true, true)]
    [InlineData("added", true, true)]
    [InlineData("committed, -index", false, true)]
    [InlineData("pack, index", true, false)]
    [InlineData("reference", false, true)]
    public void MetadataFlushesFollowTheLastCoreFsyncSetting(string value, bool index, bool references)
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        var path = Path.Combine(repo.DirectoryPath, "config");
        Assert.Equal((false, false), RepositoryLayout.Open(repo.DirectoryPath).MetadataFsync);
        File.AppendAllText(path, $"\n[core]\nfsync = all\nfsync = {value}\n");
        Assert.Equal((index, references), RepositoryLayout.Open(repo.DirectoryPath).MetadataFsync);
    }

    [Fact]
    public void UserIncludesAndWorktreeValuesAreOrderedWithCaseSensitiveSubsections()
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        var dir = repo.DirectoryPath;
        var user = Path.Combine(dir, "user");
        File.WriteAllText(user, "[remote \"Origin\"]\nurl = user\n[extensions]\nobjectformat = sha256\n");
        File.AppendAllText(Path.Combine(dir, "config"), """
            [eXtensions]
                worktreeConfig
            [remote "Origin"]
                URL = local
            [include]
                path = "included file"
            [remote "origin"] url = another
            [remote "Origin"]
                url = "  text#; " ; comment
            """);
        File.WriteAllText(Path.Combine(dir, "included file"), """
            [remote "Origin"]
                url = include\
            d\t\\\"
            """);
        File.WriteAllText(Path.Combine(dir, "config.worktree"), """
            [remote "Origin"]
                url = worktree
            [core]
                bare = off
                worktree = ..
            """);

        var defaults = RepositoryLayout.Open(dir);
        Assert.Equal(["local", "  text#; ", "worktree"], Urls(defaults));
        Assert.False(defaults.IsBare);
        Assert.Equal(Directory.GetParent(dir)!.FullName, defaults.WorkingDirectory);

        var full = RepositoryLayout.Open(dir, new RepositoryOptions { GlobalConfigPath = user, FollowConfigIncludes = true });
        Assert.Equal(["user", "local", "included\t\\\"", "  text#; ", "worktree"], Urls(full));
        Assert.Equal(GitObjectFormat.Sha1, full.Format);

        static IEnumerable<string?> Urls(RepositoryLayout layout) =>
            layout.Configuration.Where(c => c.Section == "remote" && c.Subsection == "Origin" && c.Name == "url")
                .Select(c => c.Value);
    }

    [Theory]
    [InlineData("2", "")]
    [InlineData("1", "unknown = enabled")]
    [InlineData("1", "refStorage = unknown")]
    [InlineData("1", "objectFormat = sha512")]
    [InlineData("1", "compatObjectFormat = sha256")]
    [InlineData("0", "objectFormat = sha256")]
    [InlineData("0", "partialClone = origin")]
    public void UnsupportedStorageFailsAtOpen(string version, string extension)
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "config"),
            $"[core]\nrepositoryformatversion = {version}\n[extensions]\n{extension}\n");
        Assert.Throws<NotSupportedException>(() => RepositoryLayout.Open(repo.DirectoryPath));
    }

    [Fact]
    public void FormatZeroIgnoresUnknownKeysAndFormatOneMaySpecifyFilesExplicitly()
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        var config = Path.Combine(repo.DirectoryPath, "config");
        File.AppendAllText(config, "[extensions]\nunknown = okay\n");
        Assert.Equal(GitObjectFormat.Sha1, RepositoryLayout.Open(repo.DirectoryPath).Format);
        File.WriteAllText(config, "[core]\nrepositoryformatversion=1\n[extensions]\nrefstorage=files\nobjectformat=sha256\n");
        var layout = RepositoryLayout.Open(repo.DirectoryPath);
        Assert.Equal(GitObjectFormat.Sha256, layout.Format);
        Assert.True(layout.IsBare);
    }

    [Fact]
    public void RecursiveIncludesAreDisabledByDefaultAndBoundedWhenEnabled()
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        File.AppendAllText(Path.Combine(repo.DirectoryPath, "config"), "[include]\npath=config\n");
        Assert.True(RepositoryLayout.Open(repo.DirectoryPath).IsBare);
        var options = new RepositoryOptions { FollowConfigIncludes = true };
        Assert.Throws<InvalidDataException>(() => RepositoryLayout.Open(repo.DirectoryPath, options));
    }

    [Theory]
    [InlineData("bare = invalid")]
    [InlineData("repositoryformatversion")]
    [InlineData("bad = x\\x")]
    [InlineData("bad = \"unterminated")]
    [InlineData("[remote \"bad\"] extra = hi\0")]
    [InlineData("[remote \"bad")]
    public void MalformedSettingsAreRejected(string setting)
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        File.AppendAllText(Path.Combine(repo.DirectoryPath, "config"), setting + "\n");
        Assert.Throws<InvalidDataException>(() => RepositoryLayout.Open(repo.DirectoryPath));
    }
}
