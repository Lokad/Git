using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class IncomingPackTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PublicationMakesAVerifiedPackVisibleToExistingReaders(bool sha256)
    {
        using var source = new ReaderFixture(sha256, true);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var from = Repository.Open(source.DirectoryPath);
        var repo = Repository.Open(target.DirectoryPath);
        var id = ObjectId.Parse(source.TipId);
        using var obj = from.ReadObject(id);
        using var pack = new IncomingPack(repo);
        pack.Add(obj, default);
        pack.Prepare(default);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(id));
        Assert.Throws<OperationCanceledException>(() => pack.Publish(new(true)));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(id));
        pack.Publish(default);
        Assert.Equal(id, repo.ReadCommit(id).Id);
        using var duplicate = new IncomingPack(repo);
        duplicate.Add(obj, default);
        duplicate.Prepare(default);
        duplicate.Publish(default);
        var files = Directory.GetFiles(Path.Combine(target.DirectoryPath, "objects/pack"));
        Assert.Equal(2, files.Length);
        Assert.Equal(pack.Bytes, new FileInfo(Assert.Single(files, f => f.EndsWith(".pack", StringComparison.Ordinal))).Length);
    }

    [Fact]
    public void DuplicateEntriesAndCompetingPublicationDoNotOverwriteStorage()
    {
        using var source = new ReaderFixture(false, false);
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        string root = Path.Combine(target.DirectoryPath, "objects");
        using var obj = Repository.Open(source.DirectoryPath).ReadObject(ObjectId.Parse(source.BlobId));
        using (var duplicate = new IncomingPack(repo))
        {
            duplicate.Add(obj, default);
            duplicate.Add(obj, default);
            Assert.Throws<InvalidDataException>(() => duplicate.Prepare(default));
        }
        using (var pack = new IncomingPack(repo))
        {
            pack.Add(obj, default);
            pack.Prepare(default);
            string idx = Assert.Single(Directory.GetFiles(root, "*.idx", SearchOption.AllDirectories));
            string final = Path.Combine(root, "pack", Path.GetFileName(idx));
            File.WriteAllText(final + ".lock", "busy");
            Assert.Throws<GitLockException>(() => pack.Publish(default));
            Assert.Equal("busy", File.ReadAllText(final + ".lock"));
            File.Delete(final + ".lock");
            string conflict = Path.ChangeExtension(final, ".pack");
            File.WriteAllText(conflict, "foreign");
            Assert.Throws<InvalidDataException>(() => pack.Publish(default));
            Assert.Equal("foreign", File.ReadAllText(conflict));
            Assert.False(File.Exists(final));
        }
        Assert.Empty(Directory.GetDirectories(root, "incoming-*"));
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task GitVerifiesChecksumsOffsetsAndContentAcrossEncodingBoundaries(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false, empty: true);
        using var target = new ReaderFixture(sha256, false, empty: true);
        var from = Repository.Open(source.DirectoryPath);
        var repo = Repository.Open(target.DirectoryPath);
        using var pack = new IncomingPack(repo);
        foreach (int length in new[] { 0, 1, 15, 16, 2047, 2048, 262143, 262144, (2 << 20) + 1 })
        {
            byte[] data = new byte[length];
            new Random(length).NextBytes(data);
            using var obj = from.ReadObject(ObjectId.Parse(source.WriteLoose("blob", data)));
            pack.Add(obj, default);
        }
        pack.Prepare(default);
        pack.Publish(default);
        string idx = Assert.Single(Directory.GetFiles(Path.Combine(target.DirectoryPath, "objects/pack"), "*.idx"));
        await GitCli.RunAsync(target.DirectoryPath, "verify-pack", sha256 ? "--object-format=sha256" : "--object-format=sha1", idx);
    }
}
