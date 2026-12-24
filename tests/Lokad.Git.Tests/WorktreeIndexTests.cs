using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class WorktreeIndexTests
{
    [Theory]
    [InlineData(2, GitObjectFormat.Sha1)]
    [InlineData(3, GitObjectFormat.Sha1)]
    [InlineData(4, GitObjectFormat.Sha1)]
    [InlineData(2, GitObjectFormat.Sha256)]
    [InlineData(3, GitObjectFormat.Sha256)]
    [InlineData(4, GitObjectFormat.Sha256)]
    public void AuthoringPreservesTheExistingEncodingAcrossConfigChanges(int version, GitObjectFormat format)
    {
        var root = Directory.CreateTempSubdirectory("lokad-index-");
        try
        {
            var actor = TestCommits.Actor;
            var repo = Repository.Init(root.FullName, new() { Format = format });
            var path = Path.Combine(repo.GitDirectory, "index");
            string keep = Path.Combine(root.FullName, "keep");
            File.WriteAllText(keep, "keep\n");
            var stamp = DateTime.UnixEpoch.AddDays(10000);
            File.SetLastWriteTimeUtc(keep, stamp);
            byte[]? foreign = null;
            void CheckIndex()
            {
                if (foreign != null) Assert.Equal(foreign, File.ReadAllBytes(path)[12..52]);
                var stats = new Dictionary<GitTreeEntry, IndexStat>();
                Assert.Equal(version, WorktreeIndex.Read(path, format, default, stats: stats).Version);
                Assert.Equal(stamp, stats.Single(p => p.Key.Path == new GitPath("keep")).Value.Modified);
            }
            string file = Path.Combine(root.FullName, "one");
            File.WriteAllText(file, "initial\n");
            repo.SetConfigValues("index", null, "version", [version.ToString()]);
            repo.StageAll();
            var basis = repo.Commit(actor, actor, "initial\n"u8);
            repo.HardReset(basis, actor);

            // Simulate Git's Unix stat fields and sub-tick precision on all platforms.
            byte[] index = File.ReadAllBytes(path);
            int length = index.Length - format.ByteLength();
            index[12] = 1;      // ctime
            index[12 + 15] = 7; // mtime nanoseconds
            index[12 + 19] = 2; // device
            index[12 + 23] = 3; // inode
            index[12 + 31] = 4; // uid
            index[12 + 35] = 5; // gid
            foreign = index[12..52];
            CryptographicOperations.HashData(format.HashAlgorithm(), index.AsSpan(0, length), index.AsSpan(length));
            File.WriteAllBytes(path, index);
            CheckIndex();
            repo.SetConfigValues("index", null, "version", [version == 2 ? "4" : "2"]);
            File.WriteAllText(file, "updated\n");
            var tip = repo.Commit(actor, actor, "tracked\n"u8, new() { IncludeTracked = true });
            CheckIndex();
            repo.Move(new("one"), new("two"));
            CheckIndex();
            repo.Restore(new("one"), staged: true);
            CheckIndex();
            repo.Remove(new("two"), cached: true);
            CheckIndex();
            repo.MixedReset(basis, actor);
            CheckIndex();
            repo.HardReset(basis, actor);
            CheckIndex();
            Assert.Equal(GitIntegrationStatus.FastForwarded, repo.Merge(tip, actor).Status);
            CheckIndex();
            Assert.Equal("updated\n", File.ReadAllText(file));
            repo.CheckoutDetached(basis, actor);
            CheckIndex();
            Assert.Equal("initial\n", File.ReadAllText(file));

            File.WriteAllText(file, "change\n");
            repo.Stage(new("one"));
            CheckIndex();
            File.WriteAllText(Path.Combine(root.FullName, ".gitattributes"), "keep text eol=crlf\n");
            repo.Stage(new(".gitattributes"));
            var stats = new Dictionary<GitTreeEntry, IndexStat>();
            WorktreeIndex.Read(path, format, default, stats: stats);
            Assert.DoesNotContain(stats.Keys, e => e.Path == new GitPath("keep"));
        }
        finally { root.DeleteFixture(); }
    }

    [Fact]
    public void InvalidInitialVersionDoesNotPublishAnIndexOrLeaveALock()
    {
        var root = Directory.CreateTempSubdirectory("lokad-index-");
        try
        {
            var repo = Repository.Init(root.FullName);
            repo.SetConfigValues("index", null, "version", ["5"]);
            File.WriteAllText(Path.Combine(root.FullName, "one"), "new\n");
            Assert.Throws<NotSupportedException>(() => repo.StageAll());
            Assert.False(File.Exists(Path.Combine(repo.GitDirectory, "index")));
            Assert.False(File.Exists(Path.Combine(repo.GitDirectory, "index.lock")));
        }
        finally { root.DeleteFixture(); }
    }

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
            new(new(new GitPath("b"), GitFileMode.SymbolicLink, id), GitIndexStage.Base),
            new(new(new GitPath("b"), GitFileMode.Regular, id), GitIndexStage.Ours),
            new(new(new GitPath("b"), GitFileMode.Executable, id), GitIndexStage.Theirs),
            new(new(new GitPath([255]), GitFileMode.GitLink, ObjectId.Parse(fixture.FirstCommitId)))
        ];
        using (var output = File.Create(path)) WorktreeIndex.Write(output, id.Format, entries, default, version);
        Assert.Equal(entries, WorktreeIndex.Read(path, id.Format, default).Entries);
        Assert.Throws<OperationCanceledException>(() => WorktreeIndex.Read(path, id.Format, new(true)));
        Assert.Throws<OperationCanceledException>(() => WorktreeIndex.Write(Stream.Null, id.Format, entries, new(true), version));
        Assert.Throws<InvalidDataException>(() => WorktreeIndex.Write(Stream.Null, id.Format, [entries[0], entries[0]], default, version));
        Assert.Throws<InvalidDataException>(() => WorktreeIndex.Write(Stream.Null, id.Format, [entries[2], entries[1]], default, version));
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(4, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    [InlineData(4, true)]
    public void StatRefreshMatchesFullEncodingAndDropsStaleMetadata(int version, bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var id = ObjectId.Parse(fixture.BlobId);
        var path = Path.Combine(fixture.DirectoryPath, "index");
        GitIndexEntry[] entries =
        [
            new(new(new GitPath("dir/a"), GitFileMode.Executable, id)),
            new(new(new GitPath("dir/b"), GitFileMode.Regular, id))
        ];
        var stamp = new DateTime(2010, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var expected = new Dictionary<GitTreeEntry, IndexStat> { [entries[1].File] = new(stamp, 42) };

        using var original = new MemoryStream();
        WorktreeIndex.Write(original, id.Format, entries, default, version,
            new() { [entries[0].File] = new(stamp, 3) });
        byte[] body = [.. original.ToArray()[..^id.Format.ByteLength()], .. "TEST"u8, 0, 0, 0, 0];
        body[12] = 1; // Foreign ctime.
        body[12 + 28] = 2; // Foreign uid.
        File.WriteAllBytes(path, [.. body, .. CryptographicOperations.HashData(id.Format.HashAlgorithm(), body)]);
        File.SetLastWriteTimeUtc(path, stamp); // First entry is racily clean.

        var stats = new Dictionary<GitTreeEntry, IndexStat>();
        using (var transaction = new MetadataTransaction())
        {
            transaction.Reserve(path);
            var index = WorktreeIndex.Read(path, id.Format, default, stats: stats, retainEncoding: true);
            IndexStat.Record(stats, entries[1].File, expected[entries[1].File]);
            index.Refresh!.Stage(transaction, path, default, durable: false);
            transaction.Publish(default);
        }
        using var full = new MemoryStream();
        var checksum = WorktreeIndex.Write(full, id.Format, entries, default, version, expected);
        Assert.Equal(full.ToArray(), File.ReadAllBytes(path));

        // The next refresh should only take the lock.
        using var repeat = new MetadataTransaction((step, _) => Assert.Equal(MetadataWriteStep.Lock, step));
        repeat.Reserve(path);
        var clean = WorktreeIndex.Read(path, id.Format, default, stats: new(), retainEncoding: true);
        Assert.Equal(checksum, clean.Refresh!.Stage(repeat, path, default, durable: false));
        repeat.Publish(default);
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
        WorktreeIndex.Write(stream, format, entries, default, 2);
        byte[] body = stream.ToArray()[..^20];
        GitIndexEntry[] Read() => WorktreeIndex.Read(path, format, default).Entries;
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
    [InlineData(false, 3)]
    [InlineData(true, 3)]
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
        Assert.Equal(expected, WorktreeIndex.Read(path, repo.Format, default).Entries);
        var name = new string('t', 174);
        var input = Encoding.UTF8.GetBytes($"100644 {source.BlobId} 1\t{name}\n100755 {source.TaggedBlobId} 3\t{name}\n100644 {source.BlobId} 0\tz\n");
        await GitCli.RunWithInputAsync(root, input, "update-index", "--index-info");
        var listing = await GitCli.RunAsync(root, "ls-files", "--stage", "-z");
        var entries = WorktreeIndex.Read(path, repo.Format, default).Entries;
        Assert.Equal([GitIndexStage.Base, GitIndexStage.Theirs],
            entries.Where(e => e.Path.ToString() == name).Select(e => e.Stage));
        using (var output = File.Create(path)) WorktreeIndex.Write(output, repo.Format, entries, default, version);
        Assert.Equal(listing, await GitCli.RunAsync(root, "ls-files", "--stage", "-z"));
    }
}
