using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class UploadPackTests
{
    private static readonly GitIdentity Actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishesAndRefreshesAProtocolMirror(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", "https://example.invalid/repository");
        Task<GitFetchResult> Fetch() => repo.FetchOverProtocolAsync(new GitConnection(source.DirectoryPath),
            repo.FindRemote("origin")!, Actor, new() { Prune = true }, null, default);
        var result = await Fetch();
        Assert.Equal(3, result.Updates.Count);
        Assert.Equal(source.TagId, repo.Resolve("v1").ToString());
        Assert.Equal(source.TipId, repo.Resolve("origin/main").ToString());
        Assert.Equal(0, (await Fetch()).ReceivedBytes);
        string id = source.Commit(source.TipTreeId, source.TipId, 1700000300, "incremental\n");
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/main"), id + "\n");
        var next = await Fetch();
        Assert.Single(next.Updates);
        Assert.Equal(1, next.ReceivedObjects);
        Assert.Equal(id, repo.Resolve("origin/main").ToString());
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchesAndExtendsExactHistoryOverProtocol(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", "ssh://example.invalid/repository");
        var tip = ObjectId.Parse(source.TipId);
        Task<GitFetchResult> Fetch(GitFetchOptions options) => repo.FetchOverProtocolAsync(
            new GitConnection(source.DirectoryPath), repo.FindRemote("origin")!, Actor, options, null, default);
        var first = await Fetch(new() { ExactCommit = tip, Depth = 1 });
        Assert.Equal(tip, first.FetchHead);
        Assert.True(repo.IsShallow(tip));
        Assert.Throws<ShallowHistoryException>(() => repo.Resolve("FETCH_HEAD~1"));
        await Fetch(new() { ExactCommit = tip, Deepen = 1 });
        Assert.True(repo.IsShallow(ObjectId.Parse(source.TaggedCommitId)));
        Assert.Equal(source.TaggedCommitId, repo.Resolve("FETCH_HEAD~1").ToString());
        await Fetch(new() { ExactCommit = tip, Unshallow = true });
        Assert.Equal(source.FirstCommitId, repo.Resolve("FETCH_HEAD~2").ToString());
        Assert.Empty(repo.EnumerateReferences());
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");
    }

    internal sealed class ShortStream(byte[] bytes) : MemoryStream(bytes, writable: false)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
            base.ReadAsync(buffer[..Math.Min(buffer.Length, 3)], token);
    }

    internal sealed class GitConnection(string root) : IUploadConnection
    {
        private Stream? _stream;
        public async ValueTask<Stream> ExchangeAsync(ReadOnlyMemory<byte> request, CancellationToken token)
        {
            _stream?.Dispose();
            string[] args = request.IsEmpty
                ? ["upload-pack", "--stateless-rpc", "--advertise-refs", "."]
                : ["upload-pack", "--stateless-rpc", "."];
            var bytes = await GitCli.RunWithInputAsync(root, request, args);
            return _stream = new ShortStream(bytes);
        }

        public ValueTask CompleteAsync(CancellationToken token) => ValueTask.CompletedTask;
        public ValueTask DisposeAsync()
        {
            _stream?.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task FramingHandlesShortReadsAndDistinguishesControlPackets()
    {
        using var stream = new ShortStream("00000001000200040007abc"u8.ToArray());
        var packets = new GitPackets(stream);
        foreach (int length in new[] { 0, 1, 2, 4, 7 }) Assert.Equal(length, await packets.ReadAsync(default));
        Assert.Equal("abc", packets.Text);
        await Assert.ThrowsAsync<EndOfStreamException>(() => packets.ReadAsync(default).AsTask());
        await Assert.ThrowsAsync<OperationCanceledException>(() => packets.ReadAsync(new(true)).AsTask());
        var request = new PacketRequest();
        request.Line("abc");
        request.Delimiter();
        request.Line("é");
        Assert.Equal("0008abc\n00010007é\n0000", Encoding.UTF8.GetString(request.Finish().Span));
    }

    [Theory]
    [InlineData("0003")]
    [InlineData("fffe")]
    [InlineData("0g03")]
    [InlineData("x008")]
    public async Task RefusesInvalidLengths(string input)
    {
        using var stream = new ShortStream(Encoding.ASCII.GetBytes(input));
        await Assert.ThrowsAsync<InvalidDataException>(() => new GitPackets(stream).ReadAsync(default).AsTask());
    }

    [GitTheory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task NegotiatesWithGitUploadPack(bool sha256, bool shallow)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        await using var connection = new GitConnection(source.DirectoryPath);
        var server = new UploadPack(connection);
        var refs = await server.DiscoverAsync(default);
        Assert.Equal(repo.Format, refs.Format);
        var tip = ObjectId.Parse(source.TipId);
        Assert.Equal(tip, refs.Head);
        Assert.Equal("refs/heads/main", refs.HeadTarget);
        Assert.Equal(tip, refs.Refs["refs/heads/main"]);
        Assert.Equal(source.TaggedCommitId, refs.Peeled["refs/tags/v1"].ToString());
        using var stream = new MemoryStream();
        var boundaries = await server.ReceiveAsync(stream, repo.Format,
            new() { ExactCommit = tip, Depth = shallow ? 1 : null }, [tip], [], new HashSet<ObjectId>(), null, default);
        Assert.Equal(shallow, boundaries.Contains(tip));
        await connection.CompleteAsync(default);
        using var incoming = new IncomingPack(repo);
        WirePack.Ingest(repo, stream, incoming, default);
        incoming.Prepare(default);
        incoming.Publish(default);
        Assert.Equal(tip, repo.ReadCommit(tip).Id);
        var parent = ObjectId.Parse(source.TaggedCommitId);
        if (shallow) Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(parent));
        else Assert.Equal(parent, repo.ReadCommit(parent).Id);
    }
}
