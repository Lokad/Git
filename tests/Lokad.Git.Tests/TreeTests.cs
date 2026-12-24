using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class TreeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TreeComparisonsCanTrustPackedNamesWithoutWeakeningExplicitReads(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var root = fixture.DirectoryPath;
        string tree = fixture.TipTreeId;
        File.Delete(Path.Combine(root, "objects", tree[..2], tree[2..]));
        byte[] replacement = [.. "100644 old.txt\0"u8, .. Convert.FromHexString(fixture.BlobId)];
        PackFixture.Write(Path.Combine(root, "objects", "pack"), sha256, [(tree, "tree", replacement)]);
        var repo = Repository.Open(root);
        var before = ObjectId.Parse(fixture.FirstCommitId);
        var after = ObjectId.Parse(fixture.TipId);
        var id = ObjectId.Parse(tree);
        var path = new GitPath("old.txt");
        Assert.Throws<InvalidDataException>(() => repo.ReadTree(id));
        Assert.Throws<InvalidDataException>(() => repo.FindEntry(after, path));
        Assert.Equal(GitChangeKind.Modified, Assert.Single(repo.Compare(before, after)).Kind);
        Parallel.For(0, 4, _ =>
        {
            Assert.Throws<InvalidDataException>(() => repo.FindEntry(after, path));
            Assert.Throws<InvalidDataException>(() => repo.ReadTree(id));
        });
        Assert.Throws<InvalidDataException>(() => repo.ReadObject(id));
        var strict = Repository.Open(root, new() { FullVerification = true });
        Assert.Throws<InvalidDataException>(() => strict.Compare(before, after).ToArray());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ReadsReleaseAndBranchWithoutCheckout(bool sha256, bool packed)
    {
        using var fixture = new ReaderFixture(sha256, packed);
        var repository = Repository.Open(fixture.DirectoryPath);
        var release = repository.ReadCommit(repository.ResolveCommit("v1"));
        var tip = repository.ReadCommit(repository.ResolveCommit("main"));
        var path = new GitPath(ReaderFixture.FilePath);
        var file = repository.FindEntry(tip.Id, path);
        Assert.Equal(fixture.BlobId, file!.Value.Id.ToString());
        var old = repository.FindEntry(release.Id, path);
        Assert.Equal(fixture.TaggedBlobId, old!.Value.Id.ToString());
        using var first = repository.OpenFile(release.Id, path);
        using var second = repository.OpenFile(tip.Id, path);
        Assert.Equal(ReaderFixture.TaggedFileContent, ReadAll(first));
        Assert.Equal(ReaderFixture.FileContent, ReadAll(second));
        Assert.Equal(Encoding.UTF8.GetString(ReaderFixture.FileContent), repository.ReadText(tip.Id, path));
        using var binary = repository.OpenFile(tip.Id, new GitPath("data.bin"));
        Assert.Equal(new byte[] { 0, 1, 2, 127, 128, 255, 10 }, ReadAll(binary));
        Assert.Equal(ReaderFixture.FilePath, repository.ReadText(tip.Id, new GitPath("link")));
        Assert.Null(repository.FindEntry(tip.Id, new GitPath("module/old.txt")));
        Assert.Null(repository.FindEntry(tip.Id, new GitPath("link/anything")));
        Assert.Throws<FileNotFoundException>(() => repository.OpenFile(tip.Id, new GitPath("old.txt")));
        Assert.Throws<InvalidOperationException>(() => repository.OpenFile(tip.Id, new GitPath("docs")));
        Assert.Throws<InvalidOperationException>(() => repository.OpenBlob(tip.Id));

        var files = repository.EnumerateFiles(tip.Id).ToArray();
        Assert.Equal(["data.bin", ReaderFixture.FilePath, "link", "module", "run.sh"], files.Select(e => e.Path.ToString()));
        Assert.Equal(GitFileMode.SymbolicLink, files[2].Mode);
        Assert.Equal(GitFileMode.GitLink, files[3].Mode);
        Assert.Equal(GitObjectKind.Commit, files[3].Kind);
        Assert.Equal(GitFileMode.Executable, files[4].Mode);

        // Stopping early must never publish an incomplete comparison.
        var firstChange = repository.Compare(release.Id, tip.Id).First();
        var changes = repository.Compare(release.Id, tip.Id).ToArray();
        Assert.Equal(firstChange, changes[0]);
        Assert.Equal(["data.bin", ReaderFixture.FilePath, "old.txt", "run.sh"], changes.Select(c => c.Path.ToString()));
        Assert.Equal([GitChangeKind.Added, GitChangeKind.Modified, GitChangeKind.Deleted, GitChangeKind.ModeChanged],
            changes.Select(c => c.Kind));
        Assert.Equal(old, changes[1].Before);
        Assert.Equal(file, changes[1].After);
        Assert.Equal(changes[3].Before!.Value.Id, changes[3].After!.Value.Id);
        using var cancel = new CancellationTokenSource();
        using var replay = repository.Compare(release.Id, tip.Id, cancellationToken: cancel.Token).GetEnumerator();
        Assert.True(replay.MoveNext());
        cancel.Cancel();
        Assert.Throws<OperationCanceledException>(() => replay.MoveNext());
        Assert.Empty(repository.Compare(tip.Id, tip.Id));
        using var walker = repository.EnumerateFiles(tip.Id, new CancellationToken(true)).GetEnumerator();
        Assert.Throws<OperationCanceledException>(() => walker.MoveNext());
    }

    [Fact]
    public void EqualRootsCheckBothCommitsWithoutOpeningTheTree()
    {
        using var fixture = new ReaderFixture(false, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        var missing = new string('1', 40);
        var before = Commit(fixture, missing);
        var after = ObjectId.Parse(fixture.WriteLoose("commit", Encoding.UTF8.GetBytes($"tree {missing}\n" +
            $"parent {before}\nauthor A <a> 2 +0000\ncommitter B <b> 2 +0000\n\nempty change\n")));
        Assert.Empty(repo.Compare(before, after));
        Assert.Empty(repo.Compare(after, before));
        var absent = ObjectId.Parse(missing);
        Assert.Throws<GitObjectNotFoundException>(() => repo.Compare(before, absent).ToArray());
        Assert.Throws<GitObjectNotFoundException>(() => repo.Compare(absent, absent).ToArray());
    }

    [Fact]
    public void SkipsEqualSubtreesAndDoesNotReadBlobsDuringPathQueries()
    {
        using var fixture = new ReaderFixture(false, false);
        var repository = Repository.Open(fixture.DirectoryPath);
        var missing = new string('1', 40);
        var before = Commit(fixture, Tree(fixture, ("40000 hidden", missing), ("120000 link", missing)));
        var after = Commit(fixture, Tree(fixture, ("40000 hidden", missing), ("100644 link", fixture.BlobId)));
        var link = new GitPath("link");
        Assert.Equal(fixture.BlobId, repository.FindEntry(after, link)!.Value.Id.ToString());
        Assert.Equal(GitChangeKind.TypeChanged, Assert.Single(repository.Compare(before, after)).Kind);
        Assert.Throws<GitObjectNotFoundException>(() => repository.EnumerateFiles(after).ToArray());
        Assert.Throws<GitObjectNotFoundException>(() => repository.OpenFile(before, link));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PointLookupRejectsCorruptionAfterTheMatch(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var reader = Repository.Open(fixture.DirectoryPath);
        var id = Commit(fixture, Tree(fixture, ("100644 a", fixture.BlobId),
            ("100644 a.txt", fixture.BlobId), ("40000 a", fixture.TipTreeId)));
        for (int i = 0; i < 2; i++)
            Assert.Throws<InvalidDataException>(() => reader.FindEntry(id, new GitPath("a")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReusedDirectoryFindsFilesAndDirectoriesInRawGitOrder(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        using var tree = new MemoryStream();
        void Add(string name, string id)
        {
            tree.Write(Encoding.UTF8.GetBytes(name));
            tree.WriteByte(0);
            tree.Write(Convert.FromHexString(id));
        }
        Add("100755 a.txt", fixture.BlobId);
        Add("40000 a", fixture.TipTreeId);
        Add("120000 a0", fixture.TaggedBlobId);
        for (int i = 0; i < 300; i++)
            Add($"100644 file{i:D3}", i % 2 == 0 ? fixture.BlobId : fixture.TaggedBlobId);
        tree.Write("100644 "u8);
        tree.Write([0xff, 0]);
        tree.Write(Convert.FromHexString(fixture.BlobId));
        var treeId = fixture.WriteLoose("tree", tree.ToArray());
        var tip = Commit(fixture, treeId);
        Assert.NotEmpty(repo.Compare(ObjectId.Parse(fixture.FirstCommitId), tip));
        var entries = repo.ReadTree(ObjectId.Parse(treeId));
        Assert.Null(repo.FindEntry(tip, new GitPath("absent")));
        await Parallel.ForEachAsync(entries.Reverse(), (entry, _) =>
        {
            Assert.Equal(entry, repo.FindEntry(tip, entry.Path));
            return ValueTask.CompletedTask;
        });
        Assert.Equal(fixture.BlobId, repo.FindEntry(tip, new GitPath("a/" + ReaderFixture.FilePath))!.Value.Id.ToString());
        Assert.Null(repo.FindEntry(tip, new GitPath("a.")));
        Assert.Null(repo.FindEntry(tip, new GitPath("a.txt/child")));
        Assert.Null(repo.FindEntry(tip, new GitPath("file0010")));

        tree.Write("100644 truncated"u8);
        var corrupt = Commit(fixture, fixture.WriteLoose("tree", tree.ToArray()));
        for (int i = 0; i < 3; i++)
            Assert.Throws<InvalidDataException>(() => repo.FindEntry(corrupt, new GitPath("a.txt")));
    }

    [Theory]
    [InlineData("")]
    [InlineData("/file")]
    [InlineData("a//b")]
    [InlineData("a/b/")]
    [InlineData("a/./b")]
    [InlineData("dir/..")]
    [InlineData("a\0b")]
    public void RejectsInvalidPaths(string path) => Assert.Throws<ArgumentException>(() => new GitPath(path));

    [Theory]
    [InlineData("100644 dir/file")]
    [InlineData("100644 ..")]
    [InlineData("100644 ")]
    [InlineData("0100644 foo")]
    [InlineData("104321 foo")]
    [InlineData("100644 z", "100644 a")]
    [InlineData("100644 a", "100644 a")]
    [InlineData("100644 a", "40000 a")]
    [InlineData("100644 a", "100644 a.txt", "40000 a")]
    public void RejectsCorruptTreeEntries(params string[] entries)
    {
        using var fixture = new ReaderFixture(true, false);
        var repository = Repository.Open(fixture.DirectoryPath);
        var tree = Tree(fixture, entries.Select(line => (line, fixture.BlobId)).ToArray());
        Assert.Throws<InvalidDataException>(() => repository.ReadTree(ObjectId.Parse(tree)));
        string truncated = fixture.WriteLoose("tree", "100644 path\0abc"u8.ToArray());
        Assert.Throws<InvalidDataException>(() => repository.ReadTree(ObjectId.Parse(truncated)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OrdersDirectoryTransitionsAndPreservesRawPaths(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var repository = Repository.Open(fixture.DirectoryPath);
        var (before, after) = UnusualPaths(fixture);
        var paths = repository.Compare(before, after).Select(c => c.Path).ToArray();
        Assert.Equal(["a", "a.txt", "a/nested\tfile\n", "résumé", "�"], paths.Select(p => p.ToString()));
        Assert.Equal(new GitPath(new byte[] { 255 }), paths[^1]);
        Assert.NotEqual(new GitPath("�"), paths[^1]);
        Assert.Equal(fixture.BlobId, repository.FindEntry(after, paths[^1])!.Value.Id.ToString());
    }

    [Fact]
    public void BoundsPathsAtEveryDepthAndKeepsSiblingPathsIndependent()
    {
        using var fixture = new ReaderFixture(false, false);
        var reader = Repository.Open(fixture.DirectoryPath);
        var child = Tree(fixture, ("100644 f", fixture.BlobId));
        var siblings = Commit(fixture, Tree(fixture, ("40000 a", child), ("40000 b", child)));
        var files = reader.EnumerateFiles(siblings).ToArray();
        Assert.Equal(["a/f", "b/f"], files.Select(entry => entry.Path.ToString()));
        var longName = new string('a', GitPath.Limit);
        var root = Commit(fixture, Tree(fixture, ("100644 " + longName + "b", fixture.BlobId)));
        var nested = Commit(fixture, Tree(fixture, ("40000 " + longName, child)));
        Assert.Throws<NotSupportedException>(() => reader.EnumerateFiles(root).ToArray());
        Assert.Throws<NotSupportedException>(() => reader.EnumerateFiles(nested).ToArray());
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawPathsMatchGitInBothDirections(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var reader = Repository.Open(fixture.DirectoryPath);
        var (before, after) = UnusualPaths(fixture);
        await Verify(before, after);
        await Verify(after, before);
        await Verify(reader.ResolveCommit("v1"), reader.ResolveCommit("main"));

        async Task Verify(ObjectId a, ObjectId b)
        {
            var expected = await GitCli.RunAsync(fixture.DirectoryPath, "diff-tree", "-r", "--no-renames", "--name-only",
                "-z", a.ToString(), b.ToString());
            using var output = new MemoryStream();
            foreach (var change in reader.Compare(a, b))
            {
                output.Write(change.Path.Bytes);
                output.WriteByte(0);
            }
            Assert.Equal(expected, output.ToArray());
        }
    }

    private static (ObjectId, ObjectId) UnusualPaths(ReaderFixture fixture)
    {
        var before = Commit(fixture, Tree(fixture, ("100644 a", fixture.BlobId)));
        var nested = Tree(fixture, ("100644 nested\tfile\n", fixture.BlobId));
        byte[] raw = [
            .. "100644 a.txt\0"u8, .. Convert.FromHexString(fixture.BlobId),
            .. "40000 a\0"u8, .. Convert.FromHexString(nested),
            .. "100644 résumé\0"u8, .. Convert.FromHexString(fixture.BlobId),
            .. "100644 "u8, 255, 0, .. Convert.FromHexString(fixture.BlobId)
        ];
        return (before, Commit(fixture, fixture.WriteLoose("tree", raw)));
    }

    private static string Tree(ReaderFixture fixture, params (string Entry, string Id)[] entries)
    {
        using var data = new MemoryStream();
        foreach (var (entry, id) in entries)
        {
            data.Write(Encoding.UTF8.GetBytes(entry));
            data.WriteByte(0);
            data.Write(Convert.FromHexString(id));
        }
        return fixture.WriteLoose("tree", data.ToArray());
    }

    private static ObjectId Commit(ReaderFixture fixture, string tree) =>
        ObjectId.Parse(fixture.WriteLoose("commit", Encoding.UTF8.GetBytes($"tree {tree}\n" +
            "author A <a> 1 +0000\ncommitter B <b> 2 +0000\n\ncommit\n")));

    private static byte[] ReadAll(Stream stream)
    {
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }
}
