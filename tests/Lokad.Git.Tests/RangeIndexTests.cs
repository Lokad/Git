using System.Buffers.Binary;
using System.IO.Compression;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class RangeIndexTests
{
    [Fact]
    public void FirstParentWalkPreservesTheColdLookupLimitForComparisons()
    {
        using var fixture = new ReaderFixture(true, false);
        var tip = fixture.Objects.Single(x => x.Id == fixture.TipId);
        // Fill a large name table without compressing thousands of blobs.
        using var buffer = new MemoryStream();
        PackFixture.WriteEntry(buffer, 3, []);
        var empty = buffer.ToArray();
        var rows = Enumerable.Range(1, 33000).Select(i => (i.ToString("x64"), "blob", Array.Empty<byte>())).ToList();
        rows.Add(tip);
        string pack = PackFixture.Write(Packs(fixture), true, rows, (stream, i) =>
        {
            if (i == rows.Count - 1) PackFixture.WriteEntry(stream, 1, tip.Data);
            else stream.Write(empty);
        });
        var id = ObjectId.Parse(tip.Id);
        var cache = new PackIndexCache(8 << 20);
        var store = new PackStore(Path.Combine(fixture.DirectoryPath, "objects"), id.Format, cache, fullVerification: false);
        // A first-parent walk uses its own cursor. Its reads should not
        // force the following one-off comparison to load the index.
        using (var walk = new PackStore.Cursor(store, PackStore.IndexLookup.Probe))
        {
            using var first = walk.TryRead(id, default);
            for (int i = 1; i < 101; i++)
            {
                using var commit = walk.TryReadActiveOrCached(id, default);
                Assert.Equal(id, commit!.Id);
            }
        }
        for (int i = 0; i < 64; i++)
        {
            using var cursor = new PackStore.Cursor(store, PackStore.IndexLookup.ProbeLarge);
            using var obj = cursor.TryRead(id, default);
            Assert.Equal(id, obj!.Id);
            if (i < 4) Assert.True(cache.IsEmpty);
        }
        Assert.NotNull(cache.Find(Path.ChangeExtension(pack, ".idx")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyStrictRangesRequireTheFullIndexChecksum(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string index = Directory.GetFiles(Packs(fixture), "*.idx").Single();
        var bytes = File.ReadAllBytes(index);
        bytes[^1] ^= 1;
        File.WriteAllBytes(index, bytes);
        var left = ObjectId.Parse(fixture.FirstCommitId);
        var right = ObjectId.Parse(fixture.TipId);
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal([right, ObjectId.Parse(fixture.TaggedCommitId)], repo.WalkRange(left, right).Select(c => c.Id));
        using var commit = repo.ReadObject(right);
        Assert.Equal(GitObjectKind.Commit, commit.Kind);
        Assert.Equal(right, repo.WalkRange(left, right, symmetric: true).First().Id);
        var strict = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        Assert.Throws<InvalidDataException>(() => strict.WalkRange(left, right).First());
        Assert.Throws<InvalidDataException>(() => strict.WalkRange(left, right, symmetric: true).First());
    }

    [Theory]
    [InlineData("index header")]
    [InlineData("fanout")]
    [InlineData("index size")]
    [InlineData("pack count")]
    [InlineData("pack trailer")]
    [InlineData("offset")]
    [InlineData("payload")]
    public void ShortWalkChecksThePackAndTheRequestedEntry(string damage)
    {
        using var fixture = new ReaderFixture(false, true);
        string index = Directory.GetFiles(Packs(fixture), "*.idx").Single();
        string pack = Path.ChangeExtension(index, ".pack");
        var table = File.ReadAllBytes(index);
        var data = File.ReadAllBytes(pack);
        int count = fixture.Objects.Count;
        int ordinal = fixture.Objects.Select(x => x.Id).Order(StringComparer.Ordinal).ToList().IndexOf(fixture.TipId);
        int crc = 1032 + count * 20 + 4 * ordinal;
        int position = crc + count * 4;
        int offset = BinaryPrimitives.ReadInt32BigEndian(table.AsSpan(position));
        switch (damage)
        {
            case "index header": table[7]++; break;
            case "fanout": table[8] = 127; break;
            case "index size": table = table[..^1]; break;
            case "pack count": data[11]--; break;
            case "pack trailer": data[^1] ^= 1; break;
            case "offset": BinaryPrimitives.WriteInt32BigEndian(table.AsSpan(position), 11); break;
            case "payload": data[offset + 8] ^= 1; break;
        }
        File.WriteAllBytes(index, table);
        File.WriteAllBytes(pack, data);
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Throws<InvalidDataException>(() => repo.WalkRange(
            ObjectId.Parse(fixture.TaggedCommitId), ObjectId.Parse(fixture.TipId)).First());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EveryVisitedCommitIsHashed(bool sha256, bool damageLeft)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var id = damageLeft ? fixture.TaggedCommitId : fixture.TipId;
        fixture.Objects.Single(x => x.Id == id).Data[^1] ^= 1;
        fixture.Repack();
        var repo = Repository.Open(fixture.DirectoryPath);
        var error = Assert.Throws<InvalidDataException>(() => repo.WalkRange(
            ObjectId.Parse(fixture.TaggedCommitId), ObjectId.Parse(fixture.TipId)).First());
        Assert.Contains("hash mismatch", error.Message);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SearchVerifiesEveryByteAcrossWindowsOfEqualPrefixes(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var entry = fixture.Objects.Single(x => x.Id == fixture.TaggedCommitId);
        // Force a very skewed bucket with a run of names matching the
        // first 64 bits. Only the real commit will pass verification.
        string prefix = entry.Id[..16];
        string Name(int i) => prefix + i.ToString("x4") + new string('0', entry.Id.Length - 20);
        var rows = Enumerable.Range(0, 257).Select(i => (Name(i), "blob", new byte[] { 1 })).ToList();
        rows.Add(entry);
        string pack = PackFixture.Write(Packs(fixture), sha256, rows);
        var cache = new PackIndexCache(1 << 20);
        var id = ObjectId.Parse(entry.Id);
        var store = new PackStore(Path.Combine(fixture.DirectoryPath, "objects"), id.Format, cache, fullVerification: false);
        using var cursor = new PackStore.Cursor(store, PackStore.IndexLookup.Probe);
        using var obj = cursor.TryRead(id, default);
        Assert.NotNull(obj);
        Assert.Equal(entry.Data, ((MemoryStream)obj.Content).ToArray());
        Assert.Null(cache.Find(Path.ChangeExtension(pack, ".idx")));
        Assert.Null(cursor.TryReadActiveOrCached(ObjectId.Parse(Name(257)), default));
    }

    [Theory]
    [InlineData(false, 2050)]
    [InlineData(false, 8192)]
    [InlineData(true, 64)]
    public void FallsBackForLongCommitsAndLargeOffsets(bool largeOffsets, int length)
    {
        using var fixture = new ReaderFixture(false, false);
        string tip = fixture.Commit(fixture.TipTreeId, fixture.TipId, 1700000300, new string('x', length));
        var rows = fixture.Objects.Where(x => x.Type == "commit").Reverse().ToArray();
        PackFixture.Write(Packs(fixture), false, rows, largeOffsets: largeOffsets);
        foreach (var (id, _, _) in rows)
            File.Delete(Path.Combine(fixture.DirectoryPath, "objects", id[..2], id[2..]));
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal([tip, fixture.TipId], repo.WalkRange(ObjectId.Parse(fixture.TaggedCommitId),
            ObjectId.Parse(tip)).Select(c => c.Id.ToString()));
    }

    [Theory]
    [InlineData(320, false)]
    [InlineData(2927, false)]
    [InlineData(8193, false)]
    [InlineData(32768, false)]
    [InlineData(Scratch.MemoryLimit + 1, true)]
    public void StoredBlocksUseTheProbeUpToTheSnapshotLimit(int length, bool fallback)
    {
        using var fixture = new ReaderFixture(false, false, empty: true);
        var data = new byte[length];
        var id = ObjectId.Parse(fixture.WriteLoose("commit", data));
        var next = PackFixture.Blob("next"u8.ToArray());
        var pack = PackFixture.Write(Packs(fixture), false, [(id.ToString(), "commit", data), next], (file, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(file, 1, data, level: CompressionLevel.NoCompression);
            else PackFixture.WriteEntry(file, 3, next.Data);
        });
        var cache = new PackIndexCache(1 << 20);
        var store = new PackStore(Path.Combine(fixture.DirectoryPath, "objects"), id.Format, cache, fullVerification: false);
        using var cursor = new PackStore.Cursor(store, PackStore.IndexLookup.Probe);
        using var commit = cursor.TryRead(id, default);
        Assert.NotNull(commit);
        Assert.True(commit.Content.CanSeek);
        var actual = new byte[length];
        commit.Content.ReadExactly(actual);
        Assert.Equal(data, actual);
        Assert.Equal(fallback, cache.Find(Path.ChangeExtension(pack, ".idx")) != null);
    }

    [Fact]
    public void TrailingGarbageCannotMasqueradeAsTheNextEntry()
    {
        using var fixture = new ReaderFixture(false, false);
        var rows = fixture.Objects.Where(x => x.Type == "commit").ToArray();
        PackFixture.Write(Packs(fixture), false, rows, (file, i) =>
        {
            PackFixture.WriteEntry(file, 1, rows[i].Data);
            if (i == 1) file.WriteByte(0);
        });
        foreach (var (id, _, _) in rows)
            File.Delete(Path.Combine(fixture.DirectoryPath, "objects", id[..2], id[2..]));
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Throws<InvalidDataException>(() => repo.WalkRange(
            ObjectId.Parse(fixture.FirstCommitId), ObjectId.Parse(fixture.TipId)).First());
    }

    [Theory]
    [InlineData(false, 2, false)]
    [InlineData(true, 2, false)]
    [InlineData(false, 2, true)]
    [InlineData(true, 2, true)]
    [InlineData(false, 64, false)]
    [InlineData(true, 65, false)]
    public void DeltasVerifyNamedBasesAndFallBackAtTheDepthLimit(bool sha256, int depth, bool corrupt)
    {
        using var fixture = new ReaderFixture(sha256, false, empty: true);
        var rows = Enumerable.Range(0, depth + 1).Select(i =>
        {
            byte[] data = [1, 2, 3, (byte)i];
            return (Id: fixture.WriteLoose("commit", data), Type: "commit", Data: data);
        }).ToArray();
        long previous = 0;
        var pack = PackFixture.Write(Packs(fixture), sha256, rows, (file, i) =>
        {
            long start = file.Position;
            if (i == 0) PackFixture.WriteEntry(file, 1, rows[i].Data);
            else
            {
                // Copy three bytes. Even when the next delta overwrites
                // the damaged fourth byte, the bad version must fail.
                byte value = corrupt && i == 1 ? (byte)99 : (byte)i;
                byte[] edit = [4, 4, 0x90, 3, 1, value];
                if (i % 2 == 0) PackFixture.WriteEntry(file, 7, edit, Convert.FromHexString(rows[i - 1].Id));
                else PackFixture.WriteEntry(file, 6, edit, [checked((byte)(start - previous))]);
            }
            previous = start;
        });
        var id = ObjectId.Parse(rows[^1].Id);
        var cache = new PackIndexCache(1 << 20);
        var store = new PackStore(Path.Combine(fixture.DirectoryPath, "objects"), id.Format, cache, fullVerification: false);
        using var cursor = new PackStore.Cursor(store, PackStore.IndexLookup.Probe);
        if (corrupt)
        {
            var error = Assert.Throws<InvalidDataException>(() => cursor.TryRead(id, default));
            Assert.Contains("hash mismatch", error.Message);
        }
        else
        {
            using var obj = cursor.TryRead(id, default);
            Assert.NotNull(obj);
            Assert.Equal(rows[^1].Data, ((MemoryStream)obj.Content).ToArray());
        }
        Assert.Equal(depth > 64, cache.Find(Path.ChangeExtension(pack, ".idx")) != null);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpenFileChecksTheResultAndStrictReadsAlsoVerifyOffsetBases(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false, empty: true);
        var basis = PackFixture.Blob("old!"u8.ToArray(), sha256);
        var result = PackFixture.Blob("old?"u8.ToArray(), sha256);
        var tree = fixture.Tree(("100644 file", result.Id));
        var tip = ObjectId.Parse(fixture.Commit(tree, null, 1700000000, "test\n"));
        long start = 0;
        PackFixture.Write(Packs(fixture), sha256, [basis, result], (stream, i) =>
        {
            if (i == 0)
            {
                start = stream.Position;
                // The delta overwrites the only damaged byte.
                PackFixture.WriteEntry(stream, 3, "old."u8.ToArray());
            }
            else PackFixture.WriteEntry(stream, 6, [4, 4, 0x90, 3, 1, (byte)'?'],
                [checked((byte)(stream.Position - start))]);
        });

        var repo = Repository.Open(fixture.DirectoryPath);
        using var file = repo.OpenFile(tip, new GitPath("file"));
        var bytes = new byte[result.Data.Length];
        file.ReadExactly(bytes);
        Assert.Equal(result.Data, bytes);
        var strict = Repository.Open(fixture.DirectoryPath, new() { FullVerification = true });
        Assert.Throws<InvalidDataException>(() => strict.OpenFile(tip, new GitPath("file")));
        Assert.Throws<InvalidDataException>(() => repo.OpenBlob(ObjectId.Parse(basis.Id)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AProbeKeepsItsOwnHandlesAndObservesCancellation(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var left = ObjectId.Parse(fixture.TaggedCommitId);
        var right = ObjectId.Parse(fixture.TipId);
        var store = new PackStore(Path.Combine(fixture.DirectoryPath, "objects"), left.Format, fullVerification: false);
        using var cursor = new PackStore.Cursor(store, PackStore.IndexLookup.Probe);
        using var first = cursor.TryRead(left, default);
        Assert.NotNull(first);
        foreach (string file in Directory.GetFiles(Packs(fixture))) File.Move(file, file + ".old");
        Assert.Throws<OperationCanceledException>(() => cursor.TryReadActiveOrCached(right, new CancellationToken(true)));
        using var tip = cursor.TryReadActiveOrCached(right, default);
        Assert.NotNull(tip);
        Assert.Equal(right, tip.Id);
        Assert.Null(store.TryRead(right, default));
    }

    [Fact]
    public void PackChecksumsAgreeWithBytewiseUpdatesAtEveryAlignment()
    {
        Assert.Equal(0xcbf43926u, Crc32.Append(0, "123456789"u8));
        var input = new byte[1032];
        new Random(5821).NextBytes(input);
        for (int start = 0; start < 8; start++)
        {
            uint state = 0;
            for (int length = 1; length <= 1024; length++)
            {
                state = Crc32.Append(state, input.AsSpan(start + length - 1, 1));
                Assert.Equal(state, Crc32.Append(0, input.AsSpan(start, length)));
            }
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ColdCursorCanSkipAnUnrelatedIndexButStillFindsBothPacks(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var rows = fixture.Objects.ToArray();
        var last = rows[^1];
        string large = PackFixture.Write(Packs(fixture), sha256, rows[..^1]);
        string small = PackFixture.Write(Packs(fixture), sha256, [last]);
        var cache = new PackIndexCache(1 << 20);
        var id = ObjectId.Parse(last.Id);
        var store = new PackStore(Path.Combine(fixture.DirectoryPath, "objects"), id.Format, cache);
        using var cursor = new PackStore.Cursor(store);
        using var tip = cursor.TryRead(id, default);
        Assert.NotNull(tip);
        Assert.NotNull(cache.Find(Path.ChangeExtension(small, ".idx")));
        Assert.Null(cache.Find(Path.ChangeExtension(large, ".idx")));
        using var other = cursor.TryRead(ObjectId.Parse(fixture.FirstCommitId), default);
        Assert.NotNull(other);
        Assert.NotNull(cache.Find(Path.ChangeExtension(large, ".idx")));
    }

    private static string Packs(ReaderFixture fixture) => Path.Combine(fixture.DirectoryPath, "objects", "pack");
}
