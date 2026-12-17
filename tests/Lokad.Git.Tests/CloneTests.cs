using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class CloneTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-clone-tests-");
    private string Target => Path.Combine(_root.FullName, "copy");
    public void Dispose() => _root.Delete(recursive: true);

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
        var repo = Repository.CloneBare(url, Target);
        Assert.True(repo.IsBare);
        Assert.Equal(Target, repo.CommonDirectory);
        Assert.Equal(new GitReference("HEAD", ObjectId.Parse(source.TipId), "refs/heads/main"), repo.FindReference("HEAD"));
        Assert.Equal(["refs/heads/main", "refs/tags/light", "refs/tags/v1"],
            repo.EnumerateReferences().Select(r => r.Name).Order());
        Assert.Equal(source.TagId, repo.Resolve("v1").ToString());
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
        var repo = Repository.CloneBare(source.DirectoryPath, Target, revision == "exact" ? source.TaggedCommitId : revision);
        Assert.Equal(new GitReference("HEAD", ObjectId.Parse(source.TaggedCommitId), branch), repo.FindReference("HEAD"));
        Assert.Equal(source.TipId, repo.Resolve("main").ToString());
    }

    [Fact]
    public void ClonesUnbornBranchFromWorkingRepository()
    {
        var path = Path.Combine(_root.FullName, "working tree #1");
        Repository.Init(path, new() { InitialBranch = "topic", Format = GitObjectFormat.Sha256 });
        var repo = Repository.CloneBare(new Uri(path).AbsoluteUri, Target);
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
        Assert.Throws<GitObjectNotFoundException>(() => Repository.CloneBare(source.DirectoryPath, Target));
        Assert.Empty(_root.GetFileSystemInfos());
        File.WriteAllText(Path.Combine(source.DirectoryPath, "shallow"), source.TaggedCommitId + "\n");
        var clone = Repository.CloneBare(source.DirectoryPath, Target);
        Assert.True(clone.IsShallow(ObjectId.Parse(source.TaggedCommitId)));
    }

    [Fact]
    public void RefusesInvalidInputsAndCleansUpAfterCorruption()
    {
        using var source = new ReaderFixture(false, false);
        string root = source.DirectoryPath;
        Assert.Throws<OperationCanceledException>(() => Repository.CloneBare(root, Target, cancellationToken: new(true)));
        Assert.Throws<ArgumentException>(() => Repository.CloneBare(root, Path.Combine(root, "objects/new")));
        Assert.Throws<DirectoryNotFoundException>(() => Repository.CloneBare(Path.Combine(root, "refs"), Target));
        Assert.Throws<ArgumentException>(() => Repository.CloneBare("file://remote/repo", Target));
        Assert.Throws<NotSupportedException>(() => Repository.CloneBare("https://example.invalid/repo", Target));
        Assert.Throws<KeyNotFoundException>(() => Repository.CloneBare(root, Target, "missing"));
        Assert.Empty(_root.GetFileSystemInfos());
        Directory.CreateDirectory(Target);
        File.WriteAllText(Loose(source, source.BlobId), "corrupt");
        Assert.Throws<InvalidDataException>(() => Repository.CloneBare(root, Target));
        Assert.Empty(Directory.GetFileSystemEntries(Target));
        Assert.Single(_root.GetFileSystemInfos());
        var keep = Path.Combine(Target, "keep");
        File.WriteAllText(keep, "mine");
        Assert.Throws<IOException>(() => Repository.CloneBare(root, Target));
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
        Repository.CloneBare(uri, Target, "v1");
        await GitCli.RunAsync(Target, "fsck", "--strict");
        await Compare("show-ref", "--head", "--dereference");
        await Compare("config", "--get-regexp", "^remote\\.");
        async Task Compare(params string[] args) =>
            Assert.Equal(await GitCli.RunAsync(native, args), await GitCli.RunAsync(Target, args));
    }

    private static string Loose(ReaderFixture fixture, string id) =>
        Path.Combine(fixture.DirectoryPath, "objects", id[..2], id[2..]);
}
