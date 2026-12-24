using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class WorkingCloneTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-working-");
    private string Target => Path.Combine(_root.FullName, "copy");
    private string FileAt(string path) => Path.Combine(Target, path);
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void TracksBranchesAndMaterializesFiles(bool sha256, bool packed)
    {
        using var source = new ReaderFixture(sha256, packed);
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/topic"), source.TaggedCommitId + "\n");
        Directory.CreateDirectory(Target);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        Assert.Equal(Target, repo.WorkingDirectory);
        Assert.Equal(source.TipId, repo.Resolve("HEAD").ToString());
        Assert.Equal("refs/remotes/origin/main", repo.FindUpstream()?.TrackingRef);
        Assert.Equal(repo.Resolve("HEAD"), repo.FindUpstream()?.Id);
        Assert.Equal("refs/remotes/origin/main", repo.FindReference("refs/remotes/origin/HEAD")?.SymbolicTarget);
        Assert.Null(repo.FindReference("refs/heads/topic"));
        Assert.Equal(source.TaggedCommitId, repo.Resolve("origin/topic").ToString());
        Assert.Equal(source.TagId, repo.Resolve("v1").ToString());
        Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(FileAt(ReaderFixture.FilePath)));
        Assert.Empty(Directory.GetFileSystemEntries(FileAt("module")));
        Assert.False(File.Exists(FileAt("old.txt")));
        if (!OperatingSystem.IsWindows())
        {
            Assert.True(File.GetUnixFileMode(FileAt("run.sh")).HasFlag(UnixFileMode.UserExecute));
            Assert.Equal(ReaderFixture.FilePath, new FileInfo(FileAt("link")).LinkTarget);
        }
        else Assert.Equal(ReaderFixture.FilePath, File.ReadAllText(FileAt("link")));
        var index = WorktreeIndex.Read(FileAt(".git/index"), repo.Format, default).Entries;
        Assert.Equal(repo.EnumerateFiles(repo.Resolve("HEAD")), index.Select(i => i.File));
    }

    [Theory]
    [InlineData("release")]
    [InlineData("v1")]
    [InlineData(null)]
    public void SelectsRequestedRevisionButKeepsOriginDefault(string? revision)
    {
        using var source = new ReaderFixture(false, true);
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/release"), source.TaggedCommitId + "\n");
        var repo = Repository.Clone(new Uri(source.DirectoryPath).AbsoluteUri, Target, revision ?? source.TaggedCommitId);
        Assert.Equal(source.TaggedCommitId, repo.Resolve("HEAD").ToString());
        Assert.Equal(revision == "release" ? "refs/heads/release" : null, repo.FindReference("HEAD")?.SymbolicTarget);
        Assert.Equal(revision == "release" ? "refs/remotes/origin/release" : null, repo.FindUpstream()?.TrackingRef);
        Assert.Equal("refs/remotes/origin/main", repo.FindReference("refs/remotes/origin/HEAD")?.SymbolicTarget);
        Assert.True(File.Exists(FileAt("old.txt")));
        Assert.Equal(ReaderFixture.TaggedFileContent, File.ReadAllBytes(FileAt(ReaderFixture.FilePath)));
        if (!OperatingSystem.IsWindows()) Assert.False(File.GetUnixFileMode(FileAt("run.sh")).HasFlag(UnixFileMode.UserExecute));
    }

    [Fact]
    public void EmptyCloneHasTrackingAndNoIndex()
    {
        using var source = new ReaderFixture(true, false, empty: true);
        var repo = Repository.Clone(source.DirectoryPath, Target);
        Assert.Equal(new GitReference("HEAD", null, "refs/heads/main"), repo.FindReference("HEAD"));
        Assert.Equal("refs/remotes/origin/main", repo.FindUpstream()?.TrackingRef);
        Assert.Empty(repo.EnumerateReferences());
        Assert.False(File.Exists(FileAt(".git/index")));
    }

    [Theory]
    [InlineData(".GiT")]
    [InlineData(".git. ")]
    [InlineData("GIT~1")]
    [InlineData("path\\escape")]
    [InlineData("bad:stream")]
    public void RefusesMetadataAliasesAndAmbiguousNames(string name)
    {
        using var source = new ReaderFixture(false, false);
        var tree = source.Tree(("100644 " + name, source.BlobId));
        SetMain(source, tree);
        Assert.Throws<InvalidDataException>(() => Repository.Clone(source.DirectoryPath, Target));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [Fact]
    public void ChecksWindowsNamesAndCaseFoldingIncludingDirectoryAliases()
    {
        foreach (var name in new[] { "aux", "com1.txt", "NUL", "LPT³.exe", "name.", "file " })
            Assert.Throws<InvalidDataException>(() => WorktreePaths.ValidateComponent(name, true));
        var repo = Repository.Init(Target);
        repo.SetConfigValues("core", null, "ignorecase", ["true"]);
        var paths = new WorktreePaths(repo);
        GitTreeEntry Entry(string name) => new(new GitPath(name), GitFileMode.Regular, default);
        Assert.Throws<InvalidDataException>(() => paths.Validate([Entry("File"), Entry("file")], default));
        Assert.Throws<InvalidDataException>(() => paths.Validate([Entry("Dir/x"), Entry("dir/y")], default));
        Assert.Throws<InvalidDataException>(() => paths.Validate([Entry("DIR"), Entry("dir/file")], default));
        Assert.Throws<InvalidDataException>(() => paths.Validate([Entry("dir/file"), Entry("DIR")], default));
        Assert.Throws<InvalidDataException>(() => paths.Validate([Entry("dir/.Git. /config")], default));
    }

    [Fact]
    public void RefusesLinksOutsideTheTreeWithoutWritingThroughThem()
    {
        if (OperatingSystem.IsWindows()) return;
        using var source = new ReaderFixture(false, false);
        SetMain(source, source.Tree(("120000 link", source.WriteLoose("blob", "../outside"u8.ToArray()))));
        Assert.Throws<InvalidDataException>(() => Repository.Clone(source.DirectoryPath, Target));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [Theory]
    [InlineData("filter=lfs")]
    [InlineData("working-tree-encoding=UTF-16")]
    [InlineData("ident")]
    public void RefusesUnsupportedConversionsBeforePublication(string attribute)
    {
        using var source = new ReaderFixture(false, false);
        var attrs = source.WriteLoose("blob", Encoding.UTF8.GetBytes($"*.txt {attribute}\n"));
        SetMain(source, source.Tree(("100644 .gitattributes", attrs), ("100644 x.txt", source.BlobId)));
        Assert.Throws<NotSupportedException>(() => Repository.Clone(source.DirectoryPath, Target));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [Fact]
    public void HonorsNestedAttributesAutoDetectionAndBinaryOverrides()
    {
        using var source = new ReaderFixture(false, false);
        SetAttributes(source);
        Repository.Clone(source.DirectoryPath, Target);
        Assert.Equal("one\r\ntwo\r\n", File.ReadAllText(FileAt("dir/a.txt")));
        Assert.Equal("one\ntwo\n", File.ReadAllText(FileAt("dir/b.txt")));
        Assert.Equal("one\ntwo\n", File.ReadAllText(FileAt("dir/c.bin")));
        Assert.Equal(new byte[] { 0, 10 }, File.ReadAllBytes(FileAt("dir/d.txt")));
    }

    private static void SetAttributes(ReaderFixture source)
    {
        string Blob(string text) => source.WriteLoose("blob", Encoding.UTF8.GetBytes(text));
        string text = Blob("one\ntwo\n");
        string sub = source.Tree(("100644 .gitattributes", Blob("b.txt eol=lf\n*.bin binary\n")),
            ("100644 a.txt", text), ("100644 b.txt", text), ("100644 c.bin", text), ("100644 d.txt", Blob("\0\n")));
        SetMain(source, source.Tree(("100644 .gitattributes", Blob("dir/** text=auto eol=crlf\n")), ("40000 dir", sub)));
    }

    private static void SetMain(ReaderFixture source, string tree) =>
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/main"),
            source.Commit(tree, source.TipId, 1700000300, "test\n") + "\n");

    [GitTheory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task IndexAndWorkingFilesMatchIndependentGitCheckout(bool sha256, bool attributes)
    {
        using var source = new ReaderFixture(sha256, false);
        if (attributes) SetAttributes(source);
        var url = new Uri(source.DirectoryPath).AbsoluteUri;
        var repo = Repository.Clone(url, Target);
        var native = Path.Combine(_root.FullName, "native");
        await GitCli.RunAsync(_root.FullName, "clone", "--no-local", "-c",
            OperatingSystem.IsWindows() ? "core.symlinks=false" : "core.symlinks=true", url, native);
        await GitCli.RunAsync(Target, "fsck", "--strict");
        await Compare("show-ref", "--head");
        await Compare("ls-files", "--stage", "-z");
        await Compare("config", "--get-regexp", "^(remote|branch)\\.");
        Assert.Empty(await GitCli.RunAsync(Target, "status", "--porcelain"));
        foreach (var entry in repo.EnumerateFiles(repo.Resolve("HEAD")))
        {
            if (entry.Mode == GitFileMode.GitLink) continue;
            string name = entry.Path.ToString();
            Assert.Equal(File.ReadAllBytes(Path.Combine(native, name)), File.ReadAllBytes(FileAt(name)));
        }
        async Task Compare(params string[] args) =>
            Assert.Equal(await GitCli.RunAsync(native, args), await GitCli.RunAsync(Target, args));
    }
}
