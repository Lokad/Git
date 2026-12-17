using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class ConfigWriteTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void EditsMultilineAndInlineValuesAndPreservesUnrelatedBytes(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false, empty: true);
        var path = Path.Combine(fixture.DirectoryPath, "config");
        string unchanged = "# notes\r\n[custom \"UP\"]\r\n\tvalue = first\r\n value=second ; note\r\n";
        string text = "\uFEFF" + File.ReadAllText(path) + "[custom \"up\"] value = old\n" + unchanged +
            "[Custom \"up\"]\nValue = old\\\ncontinued\n\tother = kept\n";
        File.WriteAllText(path, text);
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        var repo = Repository.Open(fixture.DirectoryPath);
        var prior = repo.Configuration;
        string?[] values = [" one#; ", "two\nlines\t\\\"é", "", null];
        repo.SetConfigValues("CUSTOM", "up", "VaLuE", values);
        Assert.Equal(values, ReadValues(repo.Configuration));
        Assert.Equal(["old", "oldcontinued"], ReadValues(prior));
        Assert.Contains(unchanged, File.ReadAllText(path));
        Assert.Equal(["first", "second"], repo.Configuration.Where(e => e.Subsection == "UP").Select(e => e.Value));
        Assert.Equal("kept", repo.Configuration.Single(e => e.Name == "other").Value);
        Assert.Equal(repo.Configuration, Repository.Open(fixture.DirectoryPath).Configuration);
        if (!OperatingSystem.IsWindows())
            Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(path));
        long length = new FileInfo(path).Length;
        repo.SetConfigValues("custom", "up", "value", values);
        Assert.Equal(length, new FileInfo(path).Length);
        repo.SetConfigValues("custom", "up", "value", []);
        Assert.Empty(ReadValues(repo.Configuration));
        Assert.Contains(unchanged, File.ReadAllText(path));
        Assert.Empty(Directory.GetFiles(fixture.DirectoryPath, "*.lock"));

        static IEnumerable<string?> ReadValues(IReadOnlyList<GitConfigEntry> entries) =>
            entries.Where(e => e.Subsection == "up" && e.Name == "value").Select(e => e.Value);
    }

    [Fact]
    public void RereadsTheCommonFileUnderLockAndRetainsOtherConfigScopes()
    {
        using var fixture = new ReaderFixture(false, false, empty: true);
        string dir = fixture.DirectoryPath;
        string path = Path.Combine(dir, "config"), global = Path.Combine(dir, "global");
        File.WriteAllText(global, "[test] key = user\n");
        File.WriteAllText(Path.Combine(dir, "included"), "[test] key = include\n");
        File.WriteAllText(Path.Combine(dir, "config.worktree"), "[test] key = work\n");
        File.AppendAllText(path, "[include] path = included\n[extensions] worktreeConfig\n");
        var repo = Repository.Open(dir, new() { FollowConfigIncludes = true, GlobalConfigPath = global });
        File.AppendAllText(path, "[test] outside=added\n");
        repo.SetConfigValues("test", null, "key", ["local"]);
        Assert.Equal(["user", "include", "local", "work"],
            repo.Configuration.Where(e => e.Name == "key").Select(e => e.Value));
        Assert.Equal("added", repo.Configuration.Single(e => e.Name == "outside").Value);
        Assert.Equal("[test] key = user\n", File.ReadAllText(global));
        Assert.Equal("[test] key = include\n", File.ReadAllText(Path.Combine(dir, "included")));
        Assert.Equal("[test] key = work\n", File.ReadAllText(Path.Combine(dir, "config.worktree")));
    }

    [Fact]
    public void RejectedWritesLeaveTheOriginalAndForeignLocksIntact()
    {
        using var fixture = new ReaderFixture(false, false, empty: true);
        string path = Path.Combine(fixture.DirectoryPath, "config");
        var repo = Repository.Open(fixture.DirectoryPath);
        byte[] before = File.ReadAllBytes(path);
        Assert.Throws<ArgumentException>(() => repo.SetConfigValues("test", "bad\nname", "key", ["v"]));
        Assert.Throws<ArgumentException>(() => repo.SetConfigValues("test", null, "key", ["v\0x"]));
        Assert.Throws<ArgumentException>(() => repo.SetConfigValues("test", null, "x\n[other]", ["v"]));
        Assert.Throws<NotSupportedException>(() => repo.SetConfigValues("Core", null, "bare", ["false"]));
        Assert.Throws<InvalidDataException>(() => repo.SetConfigValues("test", null, "key", [new string('x', 4194304)]));
        Assert.False(File.Exists(path + ".lock"));
        File.WriteAllText(path + ".lock", "held");
        Assert.Throws<GitLockException>(() => repo.SetConfigValues("test", null, "key", ["v"]));
        Assert.Equal("held", File.ReadAllText(path + ".lock"));
        Assert.Equal(before, File.ReadAllBytes(path));
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task QuotedValuesAndSubsectionsRoundTripThroughGit(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false, empty: true);
        var dir = fixture.DirectoryPath;
        var repo = Repository.Open(dir);
        string[] values = ["", "  # comment ; ", "tab\tand\nnewline", "é\\\""];
        repo.SetConfigValues("Test", "a \"b\\c", "value", values);
        var actual = await GitCli.RunAsync(dir, "config", "--local", "-z", "--get-all", "test.a \"b\\c.value");
        Assert.Equal(Encoding.UTF8.GetBytes(string.Join("\0", values) + "\0"), actual);
    }
}
