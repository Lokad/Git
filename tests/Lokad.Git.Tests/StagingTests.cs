using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class StagingTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-stage-");
    private string Root => _root.FullName;
    private string At(string name) => Path.Combine(Root, name);
    private void Put(string name, string text) => File.WriteAllText(At(name), text);
    public void Dispose() => _root.DeleteFixture();

    [Fact]
    public void NestedAttributesOverrideOnlyTheSpecifiedSettings()
    {
        var repo = Repository.Init(Root);
        Directory.CreateDirectory(At("sub"));
        Put(".gitattributes", "*.txt text eol=lf filter=external\nunused text=invalid\n");
        Put("sub/.gitattributes", "*.txt !filter\nraw.txt !text !eol\n");
        Put("sub/raw.txt", "a\r\n");
        Put("sub/clean.txt", "a\r\n");
        repo.StagePattern("sub/*.txt");
        Assert.Equal(["a\n", "a\r\n"], repo.ReadIndex().Select(e =>
        {
            using var reader = new StreamReader(repo.OpenBlob(e.File.Id));
            return reader.ReadToEnd();
        }));
        Put("unused", "x");
        Assert.Throws<NotSupportedException>(() => repo.Stage(new("unused")));
        Assert.Equal(2, repo.ReadIndex().Count);
    }

    [Theory]
    [InlineData(".gitignore")]
    [InlineData(".gitattributes")]
    public void InvalidRulesIdentifyTheFile(string file)
    {
        var repo = Repository.Init(Root);
        Put("x", "text");
        File.WriteAllBytes(At(file), [255]);
        var error = Assert.Throws<InvalidDataException>(() => repo.Stage(new("x")));
        Assert.Contains(file, error.Message);
        Assert.IsType<System.Text.DecoderFallbackException>(error.InnerException);
        Assert.Empty(repo.ReadIndex());
    }

    [Fact]
    public void InvalidLinkTargetIdentifiesTheLink()
    {
        using var target = new MemoryStream([255]);
        var error = Assert.Throws<NotSupportedException>(() => WorktreePaths.LinkTarget(target, "sub/link"));
        Assert.Contains("sub/link", error.Message);
        Assert.IsType<System.Text.DecoderFallbackException>(error.InnerException);
    }

    [Fact]
    public void ExactStagingFallsBackToIndexedAttributesOnlyForAncestors()
    {
        var repo = Repository.Init(Root);
        Directory.CreateDirectory(At("other"));
        Put("other/.gitattributes", "* text");
        Put(".gitattributes", "*.txt text");
        repo.StageAll();
        File.Delete(At(".gitattributes"));
        File.WriteAllBytes(At("other/.gitattributes"), [255]);
        Put("x.txt", "a\r\n");
        repo.Stage(new("x.txt"));
        var entry = repo.ReadIndex().Single(e => e.Path.ToString() == "x.txt");
        Assert.Equal(repo.WriteObject(GitObjectKind.Blob, "a\n"u8), entry.File.Id);
    }

    [Fact]
    public void ExactStagingOnlyReadsIgnoreRulesOnTheSelectedPath()
    {
        var repo = Repository.Init(Root);
        Directory.CreateDirectory(At("project/src"));
        Put("project/src/a", "old");
        repo.Stage(new("project/src/a"));
        var old = Assert.Single(repo.ReadIndex()).File.Id;

        Directory.CreateDirectory(At("project/unrelated"));
        File.WriteAllBytes(At("project/unrelated/.gitignore"), [0xff]);
        Put(".gitignore", "*.log\n");
        Put("project/.gitignore", "skip\n");
        Put("project/src/a", "new");
        Put("project/src/b", "added");
        Put("project/src/c.log", "ignored");
        Put("project/src/skip", "ignored");
        repo.Stage(new("project/src/a"));
        Assert.NotEqual(old, Assert.Single(repo.ReadIndex()).File.Id);
        repo.Stage(new("project/src/b"));
        Assert.Equal(2, repo.ReadIndex().Count);
        File.Delete(At("project/src/a"));
        repo.Stage(new("project/src/a"));
        Assert.Equal("project/src/b", Assert.Single(repo.ReadIndex()).Path.ToString());
        Put("project/src/d", "added");
        repo.Stage(new("project/src"));
        Assert.Equal(["project/src/b", "project/src/d"], repo.ReadIndex().Select(e => e.Path.ToString()));
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void TracksBothSidesOfRacyEditsAndSkipsIgnoredFiles(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        Directory.CreateDirectory(At("sub"));
        Put("sub/file.txt", "aaaa");
        Put(".gitignore", "*.log\n");
        Put("sub/ignored.log", "hidden");
        Assert.All(repo.Status(), e => Assert.True(e.Untracked));
        Assert.Equal(2, repo.Status().Count);
        Assert.Throws<FileNotFoundException>(() => repo.Stage(new("sub/ignored.log")));
        repo.StagePattern("*.txt");
        var entry = Assert.Single(repo.ReadIndex());
        var time = File.GetLastWriteTimeUtc(At("sub/file.txt"));
        Put("sub/file.txt", "bbbb");
        File.SetLastWriteTimeUtc(At("sub/file.txt"), time);
        var status = Assert.Single(repo.Status(false));
        Assert.Equal(GitChangeKind.Added, status.Staged?.Kind);
        Assert.Equal(GitChangeKind.Modified, status.Unstaged?.Kind);
        Assert.Equal(entry.File, status.Unstaged?.Before);
        Assert.Equal(status.Unstaged, Assert.Single(repo.CompareUnstaged()));
        Assert.Equal(status.Staged, Assert.Single(repo.CompareStaged()));
        Assert.Throws<GitObjectNotFoundException>(() => repo.OpenBlob(status.Unstaged!.After!.Value.Id));
        repo.Stage(new("sub"));
        Assert.Equal(status.Unstaged!.After, Assert.Single(repo.ReadIndex()).File);
        Assert.Empty(repo.CompareUnstaged());
        repo.StageAll();
        Assert.Equal(2, repo.ReadIndex().Count);
        repo.Stage(new("sub/ignored.log"), force: true);
        Assert.Equal(3, repo.ReadIndex().Count);
        File.Delete(At("sub/file.txt"));
        Assert.Equal(GitChangeKind.Deleted, Assert.Single(repo.CompareUnstaged()).Kind);
        repo.StageAll();
        Assert.Equal(2, repo.ReadIndex().Count);
    }

    [Fact]
    public void UnstagedChangesAndPatchesAreIndependentOfHead()
    {
        var repo = Repository.Init(Root);
        Put("a", "initial\n");
        Put("b", "remove\n");
        repo.StageAll();
        Put("a", "changed\n");
        File.Delete(At("b"));
        Put(".git/refs/heads/main", new string('1', 40) + "\n");

        var changes = repo.CompareUnstaged();
        Assert.Equal([GitChangeKind.Modified, GitChangeKind.Deleted], changes.Select(c => c.Kind));
        var patches = repo.DiffUnstaged().ToArray();
        Assert.Equal(changes, patches.Select(p => p.Change));
        Assert.Equal(1, patches[0].Additions);
        Assert.Equal(0, patches[1].Additions);
        Assert.Throws<GitObjectNotFoundException>(() => repo.CompareStaged());
    }

    [Fact]
    public void StagingHashesEmptySmallAndStreamedFilesExactly()
    {
        var repo = Repository.Init(Root);
        foreach (int length in new[] { 0, 1, 46, 47, 48, 8192, 8193, 1048577 })
        {
            byte[] data = new byte[length];
            new Random(length).NextBytes(data);
            File.WriteAllBytes(At("sample"), data);
            repo.StageAll();
            Assert.Equal(repo.WriteObject(GitObjectKind.Blob, data), Assert.Single(repo.ReadIndex()).File.Id);
            Assert.Empty(repo.CompareUnstaged());
        }
    }

    [Fact]
    public void AttributePatternsMatchEscapedSeparatorsAndAsciiClasses()
    {
        var repo = Repository.Init(Root);
        repo.SetConfigValues("core", null, "ignorecase", ["true"]);
        Directory.CreateDirectory(At("dir"));
        Put(".gitattributes", "dir\\/[[:upper:]].txt text eol=lf\n");
        Put("dir/A.txt", "a\r\n");
        repo.Stage(new("dir/A.txt"));
        Assert.Equal(repo.WriteObject(GitObjectKind.Blob, "a\n"u8), Assert.Single(repo.ReadIndex()).File.Id);
    }

    [Fact]
    public void NormalizesSplitCrlfAndPreservesBinaryBytes()
    {
        var repo = Repository.Init(Root);
        Put(".gitattributes", "*.txt text eol=lf\n*.bin text=auto\n");
        string prefix = new('X', 65535);
        Put("a.txt", prefix + "\r\n\r\n\t\r");
        Put("b.bin", "a\0\r\nb");
        string unchanged = prefix + "\rx\n\r";
        Put("c.txt", unchanged);
        repo.StagePattern("[abc].*");
        var files = repo.ReadIndex();
        Assert.Equal(3, files.Count);
        Assert.Equal(repo.WriteObject(GitObjectKind.Blob, System.Text.Encoding.UTF8.GetBytes(prefix + "\n\n\t\r")), files[0].File.Id);
        Assert.Equal(repo.WriteObject(GitObjectKind.Blob, "a\0\r\nb"u8), files[1].File.Id);
        Assert.Equal(repo.WriteObject(GitObjectKind.Blob, System.Text.Encoding.UTF8.GetBytes(unchanged)), files[2].File.Id);
        Assert.Empty(repo.CompareUnstaged());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1048576)]
    public void AutomaticConversionPreservesBothEndsOfStreamedBinaryFiles(int nul)
    {
        var repo = Repository.Init(Root);
        Put(".gitattributes", "*.bin text=auto\n");
        var data = new byte[1048577];
        data.AsSpan().Fill((byte)'a');
        data[nul] = 0;
        "\r\n"u8.CopyTo(data.AsSpan(1));
        string path = At("data.bin");
        File.WriteAllBytes(path, data);
        repo.Stage(new("data.bin"));
        Assert.Equal(GitObject.HashPayload(repo.Format, GitObjectKind.Blob, data), Assert.Single(repo.ReadIndex()).File.Id);
        Assert.Empty(repo.CompareUnstaged(ignoreCrAtEol: true));

        var stamp = File.GetLastWriteTimeUtc(path);
        data[90000]++;
        File.WriteAllBytes(path, data);
        File.SetLastWriteTimeUtc(path, stamp);
        var edit = Assert.Single(repo.CompareUnstaged(ignoreCrAtEol: true));
        Assert.Equal(GitObject.HashPayload(repo.Format, GitObjectKind.Blob, data), edit.After!.Value.Id);
    }

    private Repository ReplaceWithText(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        Put("binary.dat", "first\r\n\0last");
        Put("control.dat", "first\r\n\u0001last");
        Put("lone.dat", "first\r\nlast\r");
        Put("text.dat", new string('a', 65535) + "\r\nlast\n");
        repo.StageAll();
        Put(".gitattributes", "*.dat text=auto\n");
        foreach (var entry in repo.ReadIndex()) Put(entry.Path.ToString(), "next\r\n");
        return repo;
    }

    [Fact]
    public void AutoConversionPreservesCrlfOnlyForIndexedText()
    {
        var repo = ReplaceWithText(GitObjectFormat.Sha1);
        var lf = repo.WriteObject(GitObjectKind.Blob, "next\n"u8);
        var crlf = repo.WriteObject(GitObjectKind.Blob, "next\r\n"u8);
        var changes = repo.CompareUnstaged();
        Assert.Equal([lf, lf, lf, crlf], changes.Select(c => c.After!.Value.Id));
        repo.StagePattern("*.dat");
        Assert.Equal([lf, lf, lf, crlf], repo.ReadIndex().Select(e => e.File.Id));
        Assert.Empty(repo.CompareUnstaged());
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task ReplacingBinaryContentUnderTextAutoMatchesGit(GitObjectFormat format)
    {
        var repo = ReplaceWithText(format);
        var index = At(".git/index");
        byte[] original = File.ReadAllBytes(index);
        repo.StageAll();
        var entries = repo.ReadIndex();
        File.WriteAllBytes(index, original);
        await GitCli.RunAsync(Root, "add", "-A");
        Assert.Equal(entries, repo.ReadIndex());
    }

    [Fact]
    public void ReadsTrackedBareRepositoryFilesWithoutCleaningOrOverwritingThem()
    {
        var repo = Repository.Init(Root);
        Directory.CreateDirectory(At("fixture/objects"));
        Directory.CreateDirectory(At("fixture/refs"));
        Put("fixture/objects/example", "data");
        Put("fixture/refs/example", "ref");
        repo.StageAll();
        Put("fixture/HEAD", "ref: refs/heads/main\n");
        Assert.Throws<GitWorktreeConflictException>(() => repo.Status());

        var tip = TestCommits.Commit(repo, [], ("fixture/HEAD", "ref: refs/heads/main\n"),
            ("fixture/objects/example", "data"), ("fixture/refs/example", "ref"));
        repo.MixedReset(tip, TestCommits.Actor);
        Assert.Empty(repo.Status());
        Put("fixture/objects/example", "edit");
        Put("fixture/other", "private");
        Assert.Equal("fixture/objects/example", Assert.Single(repo.Status()).Path.ToString());
        Assert.Single(repo.DiffUnstaged());
        Assert.Empty(repo.Clean(new() { Directories = true, IncludeIgnored = true, Delete = true }));
        Assert.True(File.Exists(At("fixture/other")));
        Assert.Throws<GitWorktreeConflictException>(() => repo.StageAll());
        Assert.Throws<GitWorktreeConflictException>(() => repo.HardReset(tip, TestCommits.Actor));
        Assert.Equal("edit", File.ReadAllText(At("fixture/objects/example")));

        Directory.CreateDirectory(At("fixture/.git"));
        Assert.Throws<GitWorktreeConflictException>(() => repo.Status());
    }

    [Fact]
    public void HandlesDirectoryReplacementsWithoutReadingThroughLinks()
    {
        var repo = Repository.Init(Root);
        Put("single", "old");
        repo.StageAll();
        File.Delete(At("single"));
        Directory.CreateDirectory(At("single"));
        Put("single/child", "inside");
        Assert.Contains(repo.Status(), item => item.Untracked && item.Path.ToString() == "single/child");
        repo.StageAll();
        Assert.Equal("single/child", Assert.Single(repo.ReadIndex()).Path.ToString());
        Directory.Delete(At("single"), true);
        Put("single", "new");
        repo.StageAll();
        Assert.Equal("single", Assert.Single(repo.ReadIndex()).Path.ToString());
        if (OperatingSystem.IsWindows()) return;
        File.Delete(At("single"));
        Directory.CreateSymbolicLink(At("single"), ".git");
        Assert.Equal(GitChangeKind.TypeChanged, Assert.Single(repo.CompareUnstaged()).Kind);
        Assert.Throws<InvalidDataException>(() => repo.StageAll());
        Assert.Equal(GitFileMode.Regular, Assert.Single(repo.ReadIndex()).File.Mode);
    }

    [Fact]
    public void StagingRejectsReplacingATrackedControlFileWithALink()
    {
        if (OperatingSystem.IsWindows()) return;
        var repo = Repository.Init(Root);
        Put(".gitmodules", "");
        repo.StageAll();
        File.Delete(At(".gitmodules"));
        File.CreateSymbolicLink(At(".gitmodules"), "target");
        Assert.Throws<InvalidDataException>(() => repo.Stage(new(".gitmodules")));
        Assert.Equal(GitFileMode.Regular, Assert.Single(repo.ReadIndex()).File.Mode);
    }

    [Fact]
    public void StagingOnePathResolvesOnlyItsConflict()
    {
        var repo = Repository.Init(Root);
        var ours = repo.WriteObject(GitObjectKind.Blob, "ours"u8);
        var theirs = repo.WriteObject(GitObjectKind.Blob, "theirs"u8);
        GitIndexEntry Stage(string name, GitIndexStage stage) =>
            new(new(new GitPath(name), GitFileMode.Regular, stage == GitIndexStage.Ours ? ours : theirs), stage);
        using (var stream = File.Create(At(".git/index")))
            WorktreeIndex.Write(stream, repo.Format,
                [Stage("a", GitIndexStage.Ours), Stage("a", GitIndexStage.Theirs),
                 Stage("b", GitIndexStage.Ours), Stage("b", GitIndexStage.Theirs)], default, 4);
        Put("a", "ours");
        Assert.All(repo.Status(), e => Assert.True(e.Conflicted));
        Assert.Empty(repo.CompareUnstaged(ignoreCrAtEol: true));
        Assert.Contains(repo.ReadIndex(), e => e.Stage != GitIndexStage.Resolved);
        repo.Stage(new("a"));
        Assert.Equal([GitIndexStage.Resolved, GitIndexStage.Ours, GitIndexStage.Theirs],
            repo.ReadIndex().Select(e => e.Stage));
        Assert.Equal(ours, Assert.Single(repo.CompareStaged()).After?.Id);
        Assert.True(repo.Status()[1].Conflicted);
        repo.Stage(new("b"));
        Assert.Equal("a", Assert.Single(repo.ReadIndex()).Path.ToString());
    }

    [Fact]
    public void LocksCancellationAndFiltersDoNotPublishPartialIndex()
    {
        var repo = Repository.Init(Root);
        Put("first", "a");
        repo.StageAll();
        byte[] before = File.ReadAllBytes(At(".git/index"));
        Put(".git/index.lock", "busy");
        Assert.Throws<GitLockException>(() => repo.StageAll());
        Assert.Equal("busy", File.ReadAllText(At(".git/index.lock")));
        File.Delete(At(".git/index.lock"));
        Put("second", "b");
        Put(".gitattributes", "second filter=unknown\n");
        Assert.Throws<NotSupportedException>(() => repo.StageAll());
        Assert.Throws<OperationCanceledException>(() => repo.StageAll(cancellationToken: new(true)));
        Assert.False(File.Exists(At(".git/index.lock")));
        Assert.Equal(before, File.ReadAllBytes(At(".git/index")));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MatchesGitAfterIndexV4ModeChangesDeletionsAndStagedEdits(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Repository.Clone(source.DirectoryPath, Root);
        Assert.Empty(repo.Status());
        File.Delete(At("data.bin"));
        Put("docs/.gitattributes", "*.txt text eol=crlf\n");
        Put(ReaderFixture.FilePath, "line\r\n");
        Put(".gitignore", "skip*\n");
        Put("skip.txt", "ignored");
        Put("added.txt", "extra");
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(At("run.sh"), UnixFileMode.UserRead | UnixFileMode.UserWrite);
        repo.StageAll();
        byte[] expected = await GitCli.RunAsync(Root, "ls-files", "-s", "-z");
        Assert.Empty(repo.CompareUnstaged());
        await GitCli.RunAsync(Root, "reset", "--mixed", "HEAD");
        await GitCli.RunAsync(Root, "add", "-A");
        await GitCli.RunAsync(Root, "update-index", "--index-version", "4");
        Assert.Equal(expected, await GitCli.RunAsync(Root, "ls-files", "-s", "-z"));
        Put("added.txt", "changed");
        var change = Assert.Single(repo.CompareUnstaged());
        Assert.Equal("added.txt", change.Path.ToString());
        repo.Stage(new("added.txt"));
        Assert.Equal(4, GitChecks.IndexVersion(At(".git/index")));
        Assert.Empty(await GitCli.RunAsync(Root, "diff", "--name-only"));
        Assert.Empty(repo.CompareUnstaged());
        Assert.Contains(repo.CompareStaged(), c => c.Kind == GitChangeKind.Deleted);
        await GitCli.RunAsync(Root, "fsck", "--strict");
    }
}
