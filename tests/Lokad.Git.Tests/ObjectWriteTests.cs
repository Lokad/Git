using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class ObjectWriteTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-write-");
    private string Target => Path.Combine(_root.FullName, "target");
    private string Objects => Path.Combine(Target, "objects");

    public void Dispose() => _root.Delete(recursive: true);

    private Repository Create(bool sha256 = false) => Repository.Init(Target, new()
    {
        Bare = true,
        Format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1
    });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritesAllFourObjectKindsFromRawPayloads(bool sha256)
    {
        using var oracle = new ReaderFixture(sha256, false);
        var repo = Create(sha256);
        WriteGraph(repo, oracle);
        Assert.Equal(oracle.TaggedCommitId, repo.ResolveCommit(oracle.TagId).ToString());
        Assert.Equal("Update documentation", repo.ReadCommit(ObjectId.Parse(oracle.TipId)).Subject);
        Assert.Equal(ReaderFixture.FileContent, ReadBytes(repo, ObjectId.Parse(oracle.BlobId)));
        Assert.Empty(Directory.GetFiles(Objects));
    }

    private static void WriteGraph(Repository repo, ReaderFixture oracle)
    {
        foreach (var (hex, type, data) in oracle.Objects)
        {
            var id = ObjectId.Parse(hex);
            var kind = Enum.Parse<GitObjectKind>(type, ignoreCase: true);
            Assert.Equal(id, repo.WriteObject(kind, data, id));
            Assert.Equal(id, repo.WriteObject(kind, new MemoryStream(data), data.Length));
            Assert.Equal(data, ReadBytes(repo, id));
        }
    }

    private static byte[] ReadBytes(Repository repo, ObjectId id)
    {
        using var obj = repo.ReadObject(id);
        var actual = new byte[obj.Length];
        obj.Content.ReadExactly(actual);
        return actual;
    }

    private sealed class ShortReads(byte[] content, Action? afterRead = null) : MemoryStream(content)
    {
        public override bool CanSeek => false;
        public override int Read(byte[] buffer, int offset, int count)
        {
            int read = base.Read(buffer, offset, Math.Min(count, 97));
            afterRead?.Invoke();
            return read;
        }
    }

    [Theory]
    [InlineData(false, 0)]
    [InlineData(true, 8192)]
    [InlineData(false, 1048577)]
    [InlineData(true, 1048577)]
    public void ShortReadsUseTheDeclaredLengthAndLeaveTheStreamOpen(bool sha256, int length)
    {
        var repo = Create(sha256);
        byte[] data = new byte[length];
        new Random(73).NextBytes(data);
        using var input = new ShortReads([.. data, 42]);
        var id = repo.WriteObject(GitObjectKind.Blob, input, length);
        Assert.Equal(PackFixture.Blob(data, sha256).Id, id.ToString());
        Assert.Equal(42, input.ReadByte());
        Assert.Equal(data, ReadBytes(repo, id));
    }

    [Fact]
    public void AbortsBeforePublicationAndCleansOnlyTheOwnedTemporaryFile()
    {
        var repo = Create();
        string other = Path.Combine(Objects, "tmp_obj_other");
        File.WriteAllText(other, "another writer");
        var wrong = ObjectId.Parse(PackFixture.Blob([42]).Id);
        Assert.Throws<InvalidDataException>(() => repo.WriteObject(GitObjectKind.Blob, [0], wrong));
        Assert.Throws<ArgumentException>(() => repo.WriteObject(GitObjectKind.Blob, [0], new ObjectId(new byte[32])));
        Assert.Throws<EndOfStreamException>(() => repo.WriteObject(GitObjectKind.Blob, new MemoryStream([1]), 2));
        using var cancellation = new CancellationTokenSource();
        using var input = new ShortReads(new byte[1024], cancellation.Cancel);
        Assert.Throws<OperationCanceledException>(() => repo.WriteObject(GitObjectKind.Blob, input, 1024,
            cancellationToken: cancellation.Token));
        using var failure = new ShortReads(new byte[1024], () => throw new IOException("injected"));
        Assert.Throws<IOException>(() => repo.WriteObject(GitObjectKind.Blob, failure, 1024));
        foreach (var kind in new[] { GitObjectKind.Tree, GitObjectKind.Commit, GitObjectKind.Tag })
            Assert.Throws<InvalidDataException>(() => repo.WriteObject(kind, "invalid"u8));
        Assert.Equal([other], Directory.GetFiles(Objects, "*", SearchOption.AllDirectories));
        Assert.Equal("another writer", File.ReadAllText(other));
    }

    [Fact]
    public async Task CompetingPublicationsVerifyAnExistingObjectAndDoNotRepairCorruption()
    {
        var repo = Create();
        var data = new byte[65537];
        new Random(117).NextBytes(data);
        var ids = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Run(() =>
            repo.WriteObject(GitObjectKind.Blob, data))));
        var id = Assert.Single(ids.Distinct());
        Assert.Equal(data, ReadBytes(repo, id));
        string path = Assert.Single(Directory.GetFiles(Objects, "*", SearchOption.AllDirectories));
        File.WriteAllBytes(path, [1, 2]);
        Assert.Throws<InvalidDataException>(() => repo.WriteObject(GitObjectKind.Blob, data));
        Assert.Equal(new byte[] { 1, 2 }, File.ReadAllBytes(path));
        Assert.Empty(Directory.GetFiles(Objects));
    }

    [Fact]
    public void RejectsLinkedFanoutAndCollidingDirectory()
    {
        var repo = Create();
        var hex = PackFixture.Blob([42]).Id;
        var fanout = Path.Combine(Objects, hex[..2]);
        if (!OperatingSystem.IsWindows())
        {
            var other = Directory.CreateDirectory(Path.Combine(_root.FullName, "other"));
            Directory.CreateSymbolicLink(fanout, other.FullName);
            Assert.Throws<NotSupportedException>(() => repo.WriteObject(GitObjectKind.Blob, [42]));
            Assert.Empty(other.GetFiles());
            Directory.Delete(fanout);
        }
        Directory.CreateDirectory(Path.Combine(fanout, hex[2..]));
        Assert.ThrowsAny<IOException>(() => repo.WriteObject(GitObjectKind.Blob, [42]));
        Assert.Empty(Directory.GetFiles(Objects));
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GitVerifiesTheWholePublishedGraph(bool sha256)
    {
        using var oracle = new ReaderFixture(sha256, false);
        var repo = Create(sha256);
        WriteGraph(repo, oracle);
        repo.UpdateReferences([
            new("refs/heads/main", null, new(ObjectId.Parse(oracle.TipId))),
            new("refs/tags/v1", null, new(ObjectId.Parse(oracle.TagId)))
        ], new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100)), "publish");
        Assert.Equal(oracle.TipId + "\n", System.Text.Encoding.ASCII.GetString(await GitCli.RunAsync(Target, "rev-parse", "HEAD")));
        Assert.Equal(oracle.TaggedCommitId + "\n",
            System.Text.Encoding.ASCII.GetString(await GitCli.RunAsync(Target, "rev-parse", "v1^{commit}")));
        await GitCli.RunAsync(Target, "fsck", "--strict");
        foreach (var (hex, type, data) in oracle.Objects)
            Assert.Equal(data, await GitCli.RunAsync(Target, "cat-file", type, hex));
    }
}
