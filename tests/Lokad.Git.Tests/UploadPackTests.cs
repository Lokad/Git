using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class UploadPackTests
{

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task PublishesAndRefreshesAProtocolMirror(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", "https://example.invalid/repository");
        Task<GitFetchResult> Fetch() => repo.FetchOverProtocolAsync(new GitCliConnection(source.DirectoryPath, "upload-pack"),
            repo.FindRemote("origin")!, Ada, new() { Prune = true }, null, default);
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
        Assert.Empty((await Fetch()).Updates);
        Assert.Empty((await Fetch()).Updates);
        repo.Repack();
        Assert.Empty((await Fetch()).Updates);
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
            new GitCliConnection(source.DirectoryPath, "upload-pack"), repo.FindRemote("origin")!, Ada, options, null, default);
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

    [Fact]
    public async Task FramingHandlesShortReadsAndDistinguishesControlPackets()
    {
        using var stream = new ShortStream("00000001000200040007abc"u8.ToArray());
        var packets = new GitPackets(stream);
        Assert.Equal(PacketKind.Flush, await packets.ReadAsync(default));
        Assert.Equal(PacketKind.Delimiter, await packets.ReadAsync(default));
        Assert.Equal(PacketKind.ResponseEnd, await packets.ReadAsync(default));
        Assert.Equal(PacketKind.Data, await packets.ReadAsync(default));
        Assert.True(packets.Data.IsEmpty);
        Assert.Equal(4, packets.WireLength);
        Assert.Equal(PacketKind.Data, await packets.ReadAsync(default));
        Assert.Equal(7, packets.WireLength);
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
        await using var connection = new GitCliConnection(source.DirectoryPath, "upload-pack");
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
        using var wire = new WirePack(repo, incoming, default);
        wire.Ingest(stream);
        incoming.Prepare(default);
        incoming.Publish(default);
        Assert.Equal(tip, repo.ReadCommit(tip).Id);
        var parent = ObjectId.Parse(source.TaggedCommitId);
        if (shallow) Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(parent));
        else Assert.Equal(parent, repo.ReadCommit(parent).Id);
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IncrementalFetchAdvertisesThePriorDestinationBeforeUnrelatedTips(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        for (int i = 0; i < 260; i++)
        {
            string tip = source.Commit(source.TipTreeId, null, 1700000100 + i, "other\n");
            File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/b" + i), tip + "\n");
        }
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", source.DirectoryPath);
        repo.Fetch("origin", Ada);
        string id = source.Commit(source.TipTreeId, source.TipId, 1700000500, "incremental\n");
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/main"), id + "\n");

        var result = await repo.FetchOverProtocolAsync(new GitCliConnection(source.DirectoryPath, "upload-pack"),
            repo.FindRemote("origin")!, Ada, new(), null, default);
        Assert.Single(result.Updates);
        Assert.Equal(1, result.ReceivedObjects);
        Assert.Equal(id, repo.Resolve("origin/main").ToString());
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RefusesOverBudgetWireDataBeforeWritingThePacket(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        await using var connection = new GitCliConnection(source.DirectoryPath, "upload-pack");
        var protocol = new UploadPack(connection);
        var refs = await protocol.DiscoverAsync(default);
        using var stream = new MemoryStream();
        await Assert.ThrowsAsync<NotSupportedException>(() => protocol.ReceiveAsync(stream, refs.Format,
            new(), [refs.Head!.Value], [], new HashSet<ObjectId>(), null, default, maxPackBytes: 1));
        Assert.Equal(0, stream.Length);
    }

    private sealed class CancelTransfer(CancellationTokenSource cancellation) : IProgress<long>
    {
        public void Report(long value) => cancellation.Cancel();
    }

    [GitTheory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public async Task FollowsTagsOnLocallyPresentObjectsAfterARewindLikeGit(bool sha256, bool protocol)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        using var native = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", source.DirectoryPath);
        await GitCli.RunAsync(native.DirectoryPath, "remote", "add", "origin", new Uri(source.DirectoryPath).AbsoluteUri);

        async Task<GitFetchResult> Fetch()
        {
            await GitCli.RunAsync(native.DirectoryPath, "fetch", "-p", "origin");
            var result = protocol
                ? await repo.FetchOverProtocolAsync(new GitCliConnection(source.DirectoryPath, "upload-pack"),
                    repo.FindRemote("origin")!, Ada, new() { Prune = true }, null, default)
                : repo.Fetch("origin", Ada, new() { Prune = true });
            string[] refs = ["for-each-ref", "--format=%(refname) %(objectname) %(*objectname)",
                "refs/tags", "refs/remotes/origin/main"];
            Assert.Equal(await GitCli.RunAsync(native.DirectoryPath, refs), await GitCli.RunAsync(target.DirectoryPath, refs));
            return result;
        }

        await Fetch();
        var upstream = Repository.Open(source.DirectoryPath);
        string branch = Path.Combine(source.DirectoryPath, "refs/heads/main");
        File.WriteAllText(branch, source.FirstCommitId + "\n");
        var parent = ObjectId.Parse(source.TaggedCommitId);
        upstream.CreateAnnotatedTag("pending", parent, Ada, "pending\n"u8);
        upstream.CreateAnnotatedTag("tree", ObjectId.Parse(source.TipTreeId), Ada, "tree\n"u8);
        upstream.CreateAnnotatedTag("blob", ObjectId.Parse(source.BlobId), Ada, "blob\n"u8);
        await Fetch();
        Assert.Equal(parent, repo.PeelTag("pending"));
        Assert.Equal(0, (await Fetch()).ReceivedBytes);
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FollowsAnnotationsOnKnownHistoryAndAdvancesTheBranch(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var upstream = Repository.Open(source.DirectoryPath);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", source.DirectoryPath);
        Task<GitFetchResult> Fetch() => repo.FetchOverProtocolAsync(new GitCliConnection(source.DirectoryPath, "upload-pack"),
            repo.FindRemote("origin")!, Ada, new() { Prune = true }, null, default);
        await Fetch();

        var tip = ObjectId.Parse(source.TipId);
        var release = upstream.CreateAnnotatedTag("release", tip, Ada, "release\n"u8);
        using var cancel = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repo.FetchOverProtocolAsync(
            new GitCliConnection(source.DirectoryPath, "upload-pack"), repo.FindRemote("origin")!, Ada,
            new(), new CancelTransfer(cancel), cancel.Token));
        Assert.Null(repo.FindReference("refs/tags/release"));
        Assert.Equal(tip, repo.Resolve("FETCH_HEAD"));
        Assert.Single((await Fetch()).Updates);
        Assert.Equal(release, repo.Resolve("release"));
        Assert.Equal(0, (await Fetch()).ReceivedBytes);

        var parent = ObjectId.Parse(source.TaggedCommitId);
        var inner = upstream.CreateAnnotatedTag("inner", parent, Ada, "inner\n"u8);
        var outer = upstream.CreateAnnotatedTag("outer", inner, Ada, "outer\n"u8);
        upstream.DeleteTag("inner", inner, Ada);
        upstream.CreateAnnotatedTag("old", tip, Ada, "old\n"u8);
        var other = Commit(upstream, [], ("x", "other"));
        upstream.CreateAnnotatedTag("unrelated", other, Ada, "other\n"u8);
        string next = source.Commit(source.TipTreeId, source.TipId, 1700000300, "advance\n");
        File.WriteAllText(Path.Combine(source.DirectoryPath, "refs/heads/main"), next + "\n");
        upstream.CreateAnnotatedTag("new", ObjectId.Parse(next), Ada, "new\n"u8);
        Assert.Equal(4, (await Fetch()).Updates.Count);
        Assert.Equal(outer, repo.Resolve("outer"));
        Assert.Equal(parent, repo.PeelTag("outer"));
        Assert.Equal(tip, repo.PeelTag("old"));
        Assert.Equal(next, repo.PeelTag("new").ToString());
        Assert.Equal(next, repo.Resolve("origin/main").ToString());
        Assert.Null(repo.FindReference("refs/tags/unrelated"));
        Assert.Empty((await Fetch()).Updates);
        await GitCli.RunAsync(target.DirectoryPath, "fsck", "--strict");
    }
}
