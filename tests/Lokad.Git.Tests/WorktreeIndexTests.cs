using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class WorktreeIndexTests
{
    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void RoundTripsRawPathsLongNamesAndStages(int version, bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var id = ObjectId.Parse(fixture.BlobId);
        var path = Path.Combine(fixture.DirectoryPath, "index");
        var common = new string('a', 4500);
        GitIndexEntry[] entries =
        [
            new(new(new GitPath(common + "01"), GitFileMode.Executable, id)),
            new(new(new GitPath(common + "02"), GitFileMode.Regular, id)),
            new(new(new GitPath("b"), GitFileMode.SymbolicLink, id), 1),
            new(new(new GitPath("b"), GitFileMode.Regular, id), 2),
            new(new(new GitPath("b"), GitFileMode.Executable, id), 3),
            new(new(new GitPath([255]), GitFileMode.GitLink, ObjectId.Parse(fixture.FirstCommitId)))
        ];
        using (var output = File.Create(path)) WorktreeIndex.Write(output, id.Format, entries, default, version);
        Assert.Equal(entries, WorktreeIndex.Read(path, id.Format, default));
        Assert.Throws<OperationCanceledException>(() => WorktreeIndex.Read(path, id.Format, new(true)));
        Assert.Throws<OperationCanceledException>(() => WorktreeIndex.Write(Stream.Null, id.Format, entries, new(true)));
        Assert.Throws<InvalidDataException>(() => WorktreeIndex.Write(Stream.Null, id.Format, [entries[0], entries[0]], default));
        Assert.Throws<InvalidDataException>(() => WorktreeIndex.Write(Stream.Null, id.Format, [entries[2], entries[1]], default));
    }

    [Fact]
    public void ChecksBoundsChecksumExtensionsFlagsAndPadding()
    {
        using var fixture = new ReaderFixture(false, false);
        string path = Path.Combine(fixture.DirectoryPath, "index");
        var format = GitObjectFormat.Sha1;
        var entries = Repository.Open(fixture.DirectoryPath).EnumerateFiles(ObjectId.Parse(fixture.TipId))
            .Select(f => new GitIndexEntry(f)).ToArray();
        using var stream = new MemoryStream();
        WorktreeIndex.Write(stream, format, entries, default);
        byte[] body = stream.ToArray()[..^20];
        GitIndexEntry[] Read() => WorktreeIndex.Read(path, format, default);
        void Replace(byte[] bytes) => File.WriteAllBytes(path, [.. bytes, .. SHA1.HashData(bytes)]);
        File.WriteAllBytes(path, body);
        Assert.Throws<InvalidDataException>(Read);
        Replace([.. body, .. "TREE"u8, 0, 0, 0, 0]);
        Assert.Equal(entries, Read());
        Replace([.. body, .. "link"u8, 0, 0, 0, 0]);
        Assert.Throws<NotSupportedException>(Read);
        Replace([.. body, .. "TREE"u8, 255, 255, 255, 255]);
        Assert.Throws<InvalidDataException>(Read);
        Replace(body[..^1]);
        Assert.Throws<InvalidDataException>(Read);
        body[12 + 60] |= 0x80;
        Replace(body);
        Assert.Throws<NotSupportedException>(Read);
        BinaryPrimitives.WriteInt32BigEndian(body.AsSpan(8), int.MaxValue);
        Replace(body);
        Assert.Throws<InvalidDataException>(Read);
    }

    [GitTheory]
    [InlineData(false, 2)]
    [InlineData(true, 2)]
    [InlineData(false, 4)]
    [InlineData(true, 4)]
    public async Task ExchangesTreeAndUnmergedStagesWithGit(bool sha256, int version)
    {
        using var source = new ReaderFixture(sha256, false);
        string root = source.DirectoryPath;
        string path = Path.Combine(root, "index");
        var repo = Repository.Open(root);
        await GitCli.RunAsync(root, "read-tree", "HEAD");
        await GitCli.RunAsync(root, "update-index", "--index-version", version.ToString());
        var expected = repo.EnumerateFiles(ObjectId.Parse(source.TipId)).Select(x => new GitIndexEntry(x)).ToArray();
        Assert.Equal(expected, WorktreeIndex.Read(path, repo.Format, default));
        var name = new string('t', 174);
        var input = Encoding.UTF8.GetBytes($"100644 {source.BlobId} 1\t{name}\n100755 {source.TaggedBlobId} 3\t{name}\n100644 {source.BlobId} 0\tz\n");
        await GitCli.RunWithInputAsync(root, input, "update-index", "--index-info");
        var listing = await GitCli.RunAsync(root, "ls-files", "--stage", "-z");
        var entries = WorktreeIndex.Read(path, repo.Format, default);
        Assert.Equal([1, 3], entries.Where(e => e.Path.ToString() == name).Select(e => e.Stage));
        using (var output = File.Create(path)) WorktreeIndex.Write(output, repo.Format, entries, default, version);
        Assert.Equal(listing, await GitCli.RunAsync(root, "ls-files", "--stage", "-z"));
    }
}
