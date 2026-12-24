using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class WirePackTests
{
    [Fact]
    public void HandlesRepeatedZlibChecksumsAndLargeMembersFromAFile()
    {
        using var remote = new ReaderFixture(false, false, empty: true);
        using var local = new ReaderFixture(false, false, empty: true);
        byte[] first = [98, 98, 98], second = [99, 96, 99];
        Assert.Equal(SmallInflater.Adler32(first), SmallInflater.Adler32(second));
        byte[] large = new byte[(4 << 20) + 1];
        new Random(1729).NextBytes(large);
        var rows = new[] { first, second, large, first[..1] }.Select(x => PackFixture.Blob(x)).ToArray();
        string file = PackFixture.Write(Path.Combine(remote.DirectoryPath, "objects/pack"), false, rows);
        var repo = Repository.Open(local.DirectoryPath);
        using var input = File.OpenRead(file);
        using var incoming = new IncomingPack(repo);
        using var wire = new WirePack(repo, incoming, default);
        wire.Ingest(input);
        incoming.Prepare(default);
        incoming.Publish(default);
        foreach (var row in rows)
        {
            var id = ObjectId.Parse(row.Id);
            using var received = wire.Find(id);
            Assert.NotNull(received);
            byte[] bytes = new byte[received.Length];
            received.Content.ReadExactly(bytes);
            Assert.Equal(row.Data, bytes);
            repo.ReadObject(id).Dispose();
        }
    }

    [Fact]
    public void RejectsADamagedMemberInsideAChecksummedPackFile()
    {
        using var remote = new ReaderFixture(false, false, empty: true);
        using var local = new ReaderFixture(false, false, empty: true);
        string file = PackFixture.Write(Path.Combine(remote.DirectoryPath, "objects/pack"), false,
            [PackFixture.Blob("first"u8.ToArray()), PackFixture.Blob("second"u8.ToArray())]);
        var bytes = File.ReadAllBytes(file);
        bytes[^21] ^= 1; // Last zlib trailer, immediately before the pack checksum.
        SHA1.HashData(bytes.AsSpan(..^20), bytes.AsSpan(^20));
        File.WriteAllBytes(file, bytes);

        var repo = Repository.Open(local.DirectoryPath);
        using var input = File.OpenRead(file);
        using var pack = new IncomingPack(repo);
        using var wire = new WirePack(repo, pack, default);
        Assert.Throws<InvalidDataException>(() => wire.Ingest(input));
        Assert.Equal(0, pack.Count);
    }

    [Fact]
    public void AppendingADeltaCanSpillItsOpenBase()
    {
        using var remote = new ReaderFixture(false, false, empty: true);
        using var local = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(local.DirectoryPath);
        var basis = PackFixture.Blob("abc"u8.ToArray());
        var filler = PackFixture.Blob(new byte[(4 << 20) - basis.Data.Length]);
        var result = PackFixture.Blob("abcd"u8.ToArray());
        string file = PackFixture.Write(Path.Combine(remote.DirectoryPath, "objects/pack"), false,
            [basis, filler, result], (stream, i) =>
            {
                if (i == 0) PackFixture.WriteEntry(stream, 3, basis.Data);
                if (i == 1) PackFixture.WriteEntry(stream, 3, filler.Data);
                if (i == 2) PackFixture.WriteEntry(stream, 7, [3, 4, 0x90, 3, 1, (byte)'d'], Convert.FromHexString(basis.Id));
            });
        using var input = File.OpenRead(file);
        using var incoming = new IncomingPack(repo);
        using var wire = new WirePack(repo, incoming, default);
        wire.Ingest(input);
        using var delta = wire.Find(ObjectId.Parse(result.Id));
        Assert.NotNull(delta);
        using var reader = new StreamReader(delta.Content);
        Assert.Equal("abcd", reader.ReadToEnd());
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void ResolvesForwardReferencesOffsetDeltasAndThinBases(bool sha256, bool thin)
    {
        using var remote = new ReaderFixture(sha256, false, empty: true);
        using var local = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(local.DirectoryPath);
        var a = PackFixture.Blob("abc"u8.ToArray(), sha256);
        var b = PackFixture.Blob("abcd"u8.ToArray(), sha256);
        var c = PackFixture.Blob("abcde"u8.ToArray(), sha256);
        if (thin) repo.WriteObject(GitObjectKind.Blob, a.Data);
        string file = PackFixture.Write(Path.Combine(remote.DirectoryPath, "objects/pack"), sha256,
            thin ? [b, c] : [b, c, a], (stream, i) =>
            {
                if (i == 0) PackFixture.WriteEntry(stream, 7, [3, 4, 0x90, 3, 1, (byte)'d'], Convert.FromHexString(a.Id));
                if (i == 1) PackFixture.WriteEntry(stream, 6, [4, 5, 0x90, 4, 1, (byte)'e'], [(byte)(stream.Position - 12)]);
                if (i == 2) PackFixture.WriteEntry(stream, 3, a.Data);
            });
        using var input = File.OpenRead(file);
        using var pack = new IncomingPack(repo);
        using var wire = new WirePack(repo, pack, default);
        wire.Ingest(input);
        Assert.Equal(thin ? 2 : 3, pack.Count);
        pack.Prepare(default);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(ObjectId.Parse(c.Id)));
        pack.Publish(default);
        if (!thin) Assert.Equal(File.ReadAllBytes(file), File.ReadAllBytes(pack.PublishedBase + ".pack"));
        foreach (var item in new[] { a, b, c })
        {
            using var obj = repo.ReadObject(ObjectId.Parse(item.Id));
            var bytes = new byte[obj.Length];
            obj.Content.ReadExactly(bytes);
            Assert.Equal(item.Data, bytes);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(65536)]
    public void AppliesResolvedDeltasAndChargesInstructionsAndResults(int length)
    {
        using var remote = new ReaderFixture(false, false, empty: true);
        using var local = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(local.DirectoryPath);
        var a = PackFixture.Blob("abc"u8.ToArray());
        var b = PackFixture.Blob("abcd"u8.ToArray());
        var c = PackFixture.Blob(new byte[length]);
        byte[] first = [3, 4, 0x90, 3, 1, (byte)'d'];
        using var program = new MemoryStream();
        program.Write(length == 1 ? [4, 1] : [4, 0x80, 0x80, 4]);
        for (int i = 0; i < length; i += 127)
        {
            int n = Math.Min(127, length - i);
            program.WriteByte((byte)n);
            program.Write(c.Data, i, n);
        }
        string file = PackFixture.Write(Path.Combine(remote.DirectoryPath, "objects/pack"), false,
            [a, b, c], (stream, i) =>
            {
                if (i == 0) PackFixture.WriteEntry(stream, 3, a.Data);
                if (i == 1) PackFixture.WriteEntry(stream, 6, first, [(byte)(stream.Position - 12)]);
                if (i == 2) PackFixture.WriteEntry(stream, 7, program.ToArray(), Convert.FromHexString(b.Id));
            });
        using var input = File.OpenRead(file);
        using var pack = new IncomingPack(repo);
        long budget = a.Data.Length + b.Data.Length + length + first.Length + program.Length;
        using var limited = new WirePack(repo, pack, default, budget - 1);
        Assert.Throws<NotSupportedException>(() => limited.Ingest(input));
        Assert.Equal(0, pack.Count);
        using var wire = new WirePack(repo, pack, default, budget);
        wire.Ingest(input);
        using var result = wire.Find(ObjectId.Parse(c.Id));
        Assert.NotNull(result);
        Assert.Equal(length, result.Length);
    }

    [Fact]
    public void RejectsChecksumFailureMissingBaseAndExpansionBeyondBudget()
    {
        using var remote = new ReaderFixture(false, true);
        using var local = new ReaderFixture(false, false, empty: true);
        string packs = Path.Combine(remote.DirectoryPath, "objects/pack");
        byte[] bytes = File.ReadAllBytes(Assert.Single(Directory.GetFiles(packs, "*.pack")));
        var repo = Repository.Open(local.DirectoryPath);
        using var pack = new IncomingPack(repo);
        using var canceled = new WirePack(repo, pack, new(true));
        Assert.Throws<OperationCanceledException>(() => canceled.Ingest(new MemoryStream(bytes)));
        using var limited = new WirePack(repo, pack, default, 1);
        using var wire = new WirePack(repo, pack, default);
        Assert.Throws<NotSupportedException>(() => limited.Ingest(new MemoryStream(bytes)));
        var header = bytes[..12];
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(8), 1_000_001);
        using var oversized = new MemoryStream([.. header, .. SHA1.HashData(header)]);
        Assert.Throws<NotSupportedException>(() => wire.Ingest(oversized));
        Assert.Equal(0, pack.Count);
        Assert.Empty(Directory.GetFiles(Path.Combine(local.DirectoryPath, "objects", "pack")));
        bytes[14] ^= 32;
        Assert.Throws<InvalidDataException>(() => wire.Ingest(new MemoryStream(bytes)));
        var delta = PackFixture.Blob("abc"u8.ToArray());
        var missing = PackFixture.Write(packs, false, [delta], (s, _) =>
            PackFixture.WriteEntry(s, 7, [2, 3, 0x90, 2, 1, (byte)'c'], new byte[20]));
        using var stream = File.OpenRead(missing);
        Assert.Throws<InvalidDataException>(() => wire.Ingest(stream));
        Assert.Empty(Directory.GetFiles(Path.Combine(local.DirectoryPath, "objects/pack")));
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task IngestsGitPackObjectsOutputAndPublishesReadablePack(bool sha256)
    {
        using var remote = new ReaderFixture(sha256, false);
        using var local = new ReaderFixture(sha256, false, empty: true);
        var additional = Enumerable.Range(0, 20).Select(i =>
            remote.WriteLoose("blob", Encoding.UTF8.GetBytes(new string('x', 8192) + i))).ToArray();
        var ids = remote.Objects.Select(x => x.Id).Concat(additional).ToArray();
        var bytes = await GitCli.RunWithInputAsync(remote.DirectoryPath,
            Encoding.ASCII.GetBytes(string.Join('\n', ids) + "\n"), "pack-objects", "--stdout", "--delta-base-offset");
        var repo = Repository.Open(local.DirectoryPath);
        using var incoming = new IncomingPack(repo);
        using var wire = new WirePack(repo, incoming, default);
        wire.Ingest(new MemoryStream(bytes));
        incoming.Prepare(default);
        incoming.Publish(default);
        Assert.Equal(ids.Length, incoming.Count);
        Assert.Equal(bytes, File.ReadAllBytes(incoming.PublishedBase + ".pack"));
        foreach (var id in ids) repo.ReadObject(ObjectId.Parse(id)).Dispose();
        await GitCli.RunAsync(local.DirectoryPath, "fsck", "--strict");
    }
}
