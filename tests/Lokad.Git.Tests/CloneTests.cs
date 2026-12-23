using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class CloneTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-clone-tests-");
    private string Target => Path.Combine(_root.FullName, "copy");
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void CopiesPacksVerbatimOnlyWhenFullySelected(bool sha256, bool extra)
    {
        using var source = new ReaderFixture(sha256, false);
        string objects = Path.Combine(source.DirectoryPath, "objects");
        foreach (var dir in Directory.GetDirectories(objects))
            if (Path.GetFileName(dir).Length == 2) Directory.Delete(dir, recursive: true);
        var rows = source.Objects.Reverse().ToList();
        var unused = PackFixture.Blob("unreachable"u8.ToArray(), sha256);
        if (extra) rows.Add(unused);
        string file = PackFixture.Write(Path.Combine(objects, "pack"), sha256, rows);
        var repo = Repository.Clone(source.DirectoryPath, Target, bare: true);
        string installed = Assert.Single(Directory.GetFiles(Path.Combine(Target, "objects/pack"), "*.pack"));
        Assert.Equal(!extra, File.ReadAllBytes(file).SequenceEqual(File.ReadAllBytes(installed)));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(unused.Id)));
        File.WriteAllText(file, "overwritten");
        Assert.Equal(source.TipId, Repository.Open(Target).ReadCommit(ObjectId.Parse(source.TipId)).Id.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FilteringKeepsForwardReferencesAndRelocatesOffsetDeltas(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false, empty: true);
        var first = PackFixture.Blob("a"u8.ToArray(), sha256);
        var second = PackFixture.Blob("ab"u8.ToArray(), sha256);
        var third = PackFixture.Blob("abc"u8.ToArray(), sha256);
        var omitted = PackFixture.Blob(new byte[256], sha256);
        string packs = Path.Combine(source.DirectoryPath, "objects", "pack");
        long start = 0;
        PackFixture.Write(packs, sha256, [third, first, omitted, second], (stream, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(stream, 7, [2, 3, 0x90, 2, 1, (byte)'c'], Convert.FromHexString(second.Id));
            if (i == 1)
            {
                start = stream.Position;
                PackFixture.WriteEntry(stream, 3, first.Data);
            }
            if (i == 2) PackFixture.WriteEntry(stream, 3, omitted.Data, level: System.IO.Compression.CompressionLevel.NoCompression);
            if (i == 3)
            {
                // Removing the intervening blob reduces the distance to one byte.
                long distance = stream.Position - start;
                PackFixture.WriteEntry(stream, 6, [1, 2, 0x90, 1, 1, (byte)'b'],
                    [(byte)(127 + (distance >> 7)), (byte)(distance & 127)]);
            }
        });
        foreach (var blob in new[] { first, second, third })
            File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/tags", blob.Id[..8]), blob.Id + "\n");

        var repo = Repository.Clone(source.DirectoryPath, Target, bare: true);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(omitted.Id)));
        string path = Assert.Single(Directory.GetFiles(Path.Combine(Target, "objects/pack"), "*.idx"));
        using var handle = RepositoryFile.OpenRead(path);
        var index = new PackIndex(handle, repo.Format, PackStore.CacheLimit, default);
        using var pack = File.OpenRead(Path.ChangeExtension(path, ".pack"));
        foreach (var (blob, type) in new[] { (first, 3), (second, 6), (third, 7) })
        {
            var id = ObjectId.Parse(blob.Id);
            using var obj = repo.ReadObject(id);
            var bytes = new byte[blob.Data.Length];
            obj.Content.ReadExactly(bytes);
            Assert.Equal(blob.Data, bytes);
            pack.Position = index.FindOffset(id);
            Assert.Equal(type, (pack.ReadByte() >> 4) & 7);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReusesCompletePacksAndCopiesOnlyMissingSelectedObjects(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        string packs = Path.Combine(source.DirectoryPath, "objects", "pack");
        var blob = source.Objects.Single(o => o.Id == source.BlobId);
        var others = source.Objects.Where(o => o.Id != blob.Id && o.Id != source.TipId).ToArray();
        foreach (var obj in source.Objects)
            if (obj.Id != source.TipId) File.Delete(Loose(source, obj.Id));

        string first = PackFixture.Write(packs, sha256, others[..7]);
        string second = PackFixture.Write(packs, sha256, others[7..]);
        // The last pack duplicates an object and supplies a selected delta
        // whose base must remain private to the source.
        var basis = PackFixture.Blob("x"u8.ToArray(), sha256);
        var duplicate = others[0];
        PackFixture.Write(packs, sha256, [basis, blob, duplicate], (stream, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(stream, 3, basis.Data);
            if (i == 1) PackFixture.WriteEntry(stream, 7,
                [1, (byte)blob.Data.Length, (byte)blob.Data.Length, .. blob.Data], Convert.FromHexString(basis.Id));
            if (i == 2) PackFixture.WriteEntry(stream, 3, duplicate.Data);
        });

        var repo = Repository.Clone(source.DirectoryPath, Target, bare: true);
        string installed = Path.Combine(Target, "objects", "pack");
        foreach (var file in new[] { first, second })
            Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(Path.Combine(installed, Path.GetFileName(file))));
        var ids = Directory.GetFiles(installed, "*.idx").SelectMany(path =>
        {
            using var file = RepositoryFile.OpenRead(path);
            return new PackIndex(file, repo.Format, PackStore.CacheLimit, default).Find("", default);
        });
        Assert.Equal(source.Objects.Select(o => o.Id).Order(), ids.Select(id => id.ToString()).Order());
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(basis.Id)));
        Assert.Equal("Documentation\nSecond edition.\n", repo.ReadText(ObjectId.Parse(source.TipId), new GitPath(ReaderFixture.FilePath)));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void BareCopyOwnsItsReachableObjects(bool sha256, bool packed)
    {
        using var source = new ReaderFixture(sha256, packed);
        string root = source.DirectoryPath;
        string unused = source.WriteLoose("blob", "unreferenced"u8.ToArray());
        Directory.CreateDirectory(Path.Combine(root, "refs/remotes/other"));
        File.WriteAllText(Path.Combine(root, "refs/remotes/other/topic"), source.TipId + "\n");
        string url = packed ? new Uri(root).AbsoluteUri : root;
        if (packed) Directory.CreateDirectory(Target);
        var repo = Repository.Clone(url, Target, bare: true);
        Assert.True(repo.IsBare);
        Assert.Equal(Target, repo.CommonDirectory);
        Assert.Equal(new GitReference("HEAD", ObjectId.Parse(source.TipId), "refs/heads/main"), repo.FindReference("HEAD"));
        Assert.Equal(["refs/heads/main", "refs/tags/light", "refs/tags/v1"],
            repo.EnumerateReferences().Select(r => r.Name).Order());
        Assert.Equal(source.TagId, repo.Resolve("v1").ToString());
        Assert.Equal(ObjectId.Parse(source.TaggedCommitId), repo.FindReference("refs/tags/v1")!.PeeledId);
        Assert.True(File.Exists(Path.Combine(Target, "packed-refs")));
        Assert.False(File.Exists(Path.Combine(Target, "refs/heads/main")));
        var remote = Assert.Single(repo.EnumerateRemotes());
        Assert.Equal("origin", remote.Name);
        Assert.Equal(url, Assert.Single(remote.FetchUrls));
        Assert.Empty(remote.FetchRefSpecs);
        Assert.False(File.Exists(Path.Combine(Target, "objects/info/alternates")));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(unused)));
        if (!packed)
            File.WriteAllText(Loose(source, source.BlobId), "changed in place");

        string away = root + "-moved";
        Directory.Move(root, away);
        try
        {
            var reopened = Repository.Open(Target);
            foreach (var (id, _, bytes) in source.Objects)
            {
                using var obj = reopened.ReadObject(ObjectId.Parse(id));
                using var actual = new MemoryStream();
                obj.Content.CopyTo(actual);
                Assert.Equal(bytes, actual.ToArray());
            }
        }
        finally { Directory.Move(away, root); }
    }

    [Theory]
    [InlineData("release", "refs/heads/release")]
    [InlineData("refs/heads/release", "refs/heads/release")]
    [InlineData("v1", null)]
    [InlineData("refs/tags/v1", null)]
    [InlineData(null, null)]
    [InlineData("exact", null)]
    public void SelectsBranchOrDetachedCommit(string? revision, string? branch)
    {
        using var source = new ReaderFixture(false, true);
        File.WriteAllText(Path.Combine(source.DirectoryPath, "HEAD"), source.TaggedCommitId + "\n");
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/release"), source.TaggedCommitId + "\n");
        var repo = Repository.Clone(source.DirectoryPath, Target, revision == "exact" ? source.TaggedCommitId : revision, bare: true);
        Assert.Equal(new GitReference("HEAD", ObjectId.Parse(source.TaggedCommitId), branch), repo.FindReference("HEAD"));
        Assert.Equal(source.TipId, repo.Resolve("main").ToString());
    }

    [Fact]
    public void ExactCloneRejectsTagObjectsAndWrongFormatsBeforePublication()
    {
        using var source = new ReaderFixture(false, true);
        Assert.Throws<InvalidDataException>(() =>
            Repository.Clone(source.DirectoryPath, Target, ObjectId.Parse(source.TagId), bare: true));
        Assert.Throws<ArgumentException>(() => Repository.Clone(source.DirectoryPath, Target, new ObjectId(new byte[32])));
        Assert.Empty(_root.GetFileSystemInfos());
    }

    [Fact]
    public void ClonesUnbornBranchFromWorkingRepository()
    {
        var path = Path.Combine(_root.FullName, "working tree #1");
        Repository.Init(path, new() { InitialBranch = "topic", Format = GitObjectFormat.Sha256 });
        var repo = Repository.Clone(new Uri(path).AbsoluteUri, Target, bare: true);
        Assert.Equal(GitObjectFormat.Sha256, repo.Format);
        Assert.Equal(new GitReference("HEAD", null, "refs/heads/topic"), repo.FindReference("HEAD"));
        Assert.Empty(repo.EnumerateReferences());
    }

    [Fact]
    public void MissingHistoryRequiresAnExplicitShallowBoundary()
    {
        using var source = new ReaderFixture(true, false);
        File.Delete(Path.Combine(source.DirectoryPath, "refs/tags/light"));
        File.Delete(Loose(source, source.FirstCommitId));
        Assert.Throws<GitObjectNotFoundException>(() => Repository.Clone(source.DirectoryPath, Target, bare: true));
        Assert.Empty(_root.GetFileSystemInfos());
        File.WriteAllText(Path.Combine(source.DirectoryPath, "shallow"), source.TaggedCommitId + "\n");
        var clone = Repository.Clone(source.DirectoryPath, Target, bare: true);
        Assert.True(clone.IsShallow(ObjectId.Parse(source.TaggedCommitId)));
    }

    [Fact]
    public void RefusesInvalidInputsAndCleansUpAfterCorruption()
    {
        using var source = new ReaderFixture(false, false);
        string root = source.DirectoryPath;
        Assert.Throws<OperationCanceledException>(() => Repository.Clone(root, Target, bare: true, cancellationToken: new(true)));
        Assert.Throws<ArgumentException>(() => Repository.Clone(root, Path.Combine(root, "objects/new"), bare: true));
        Assert.Throws<DirectoryNotFoundException>(() => Repository.Clone(Path.Combine(root, "refs"), Target, bare: true));
        Assert.Throws<ArgumentException>(() => Repository.Clone("file://remote/repo", Target, bare: true));
        Assert.Throws<NotSupportedException>(() => Repository.Clone("https://example.invalid/repo", Target, bare: true));
        Assert.Throws<KeyNotFoundException>(() => Repository.Clone(root, Target, "missing", bare: true));
        Assert.Empty(_root.GetFileSystemInfos());
        Directory.CreateDirectory(Target);
        File.WriteAllText(Loose(source, source.BlobId), "corrupt");
        Assert.Throws<InvalidDataException>(() => Repository.Clone(root, Target, bare: true));
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Assert.Single(_root.GetFileSystemInfos());
        var keep = Path.Combine(Target, "keep");
        File.WriteAllText(keep, "mine");
        Assert.Throws<IOException>(() => Repository.Clone(root, Target, bare: true));
        Assert.Equal("mine", File.ReadAllText(keep));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task BareCloneMatchesGit(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var native = Path.Combine(_root.FullName, "native");
        var uri = new Uri(source.DirectoryPath).AbsoluteUri;
        await GitCli.RunAsync(_root.FullName, "clone", "--bare", "--no-local", "-b", "v1", uri, native);
        Repository.Clone(uri, Target, "v1", bare: true);
        await GitCli.RunAsync(Target, "fsck", "--strict");
        await Compare("show-ref", "--head", "--dereference");
        await Compare("config", "--get-regexp", "^remote\\.");
        async Task Compare(params string[] args) =>
            Assert.Equal(await GitCli.RunAsync(native, args), await GitCli.RunAsync(Target, args));
    }

    private static string Loose(ReaderFixture fixture, string id) =>
        Path.Combine(fixture.DirectoryPath, "objects", id[..2], id[2..]);
}
