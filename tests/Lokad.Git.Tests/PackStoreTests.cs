using System.Buffers.Binary;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class PackStoreTests : IDisposable
{
    private readonly DirectoryInfo _objects = Directory.CreateTempSubdirectory();
    private string Packs => Path.Combine(_objects.FullName, "pack");

    public void Dispose() => _objects.Delete(recursive: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OnlyFullVerificationRequiresThePackIndexChecksum(bool sha256)
    {
        var format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1;
        var row = PackFixture.Blob("content"u8.ToArray(), sha256);
        var id = ObjectId.Parse(row.Id);
        string index = Path.ChangeExtension(PackFixture.Write(Packs, sha256, [row]), ".idx");
        var bytes = File.ReadAllBytes(index);
        bytes[^1] ^= 1;
        File.WriteAllBytes(index, bytes);

        var loose = new LooseStore(_objects.FullName, format);
        var store = new PackStore(_objects.FullName, format, fullVerification: false);
        using var cursor = new PackStore.Cursor(store);
        Assert.True(cursor.Contains(id, default, loose));
        Assert.Null(cursor.TryReadActiveOrCached(id, default));
        using var viaCursor = cursor.TryRead(id, default);
        using var direct = store.TryRead(id, default);
        Assert.Equal(id, viaCursor!.Id);
        Assert.Equal(id, direct!.Id);
        using var strict = new PackStore.Cursor(new PackStore(_objects.FullName, format));
        Assert.Throws<InvalidDataException>(() => strict.Contains(id, default, loose));
        Assert.Throws<InvalidDataException>(() => strict.TryRead(id, default));
    }

    [Fact]
    public void EvictedLocationsStayBoundedAndExpireWhenPacksAreRetired()
    {
        PackIndex Load(params (string Id, string Type, byte[] Data)[] rows)
        {
            string path = PackFixture.Write(Packs, false, rows);
            using var stream = File.OpenHandle(Path.ChangeExtension(path, ".idx"));
            return new PackIndex(stream, GitObjectFormat.Sha1, 8192, default);
        }

        var rows = Enumerable.Range(0, 65).Select(i => PackFixture.Blob(BitConverter.GetBytes(i))).ToArray();
        var ids = rows.Select(row => ObjectId.Parse(row.Id)).ToArray();
        var large = Load(rows);
        var small = Load(PackFixture.Blob("other"u8.ToArray()));
        var cache = new PackIndexCache(large.Size);
        cache.Remember("large", large);
        cache.RememberLocation(ids[0], "large");
        cache.Remember("small", small);
        Assert.Null(cache.Candidate(ids[0], default).Path); // No hints before pressure.

        cache.Remember("large", large);
        foreach (var id in ids) cache.RememberLocation(id, "large");
        cache.Remember("small", small);
        Assert.InRange(ids.Count(id => cache.Candidate(id, default).Path != null), 1, 64);
        var hint = cache.Candidate(ids[^1], default);
        Assert.Equal("large", hint.Path);
        Assert.Null(hint.Index);
        Assert.Equal(-1, hint.Offset);
        cache.Forget("large");
        Assert.All(ids, id => Assert.Null(cache.Candidate(id, default).Path));
    }

    [Fact]
    public void IndexPressureEvictsOnlyEnoughColdEntriesAndAccountsForReplacement()
    {
        PackIndex Index(int first, int count)
        {
            var rows = Enumerable.Range(first, count).Select(i => PackFixture.Blob(BitConverter.GetBytes(i))).ToArray();
            var path = PackFixture.Write(Packs, false, rows);
            using var stream = File.OpenHandle(Path.ChangeExtension(path, ".idx"));
            return new PackIndex(stream, GitObjectFormat.Sha1, 8192, default);
        }

        var a = Index(0, 1);
        var b = Index(1, 1);
        var c = Index(2, 1);
        var d = Index(3, 1);
        var large = Index(4, 10);
        var cache = new PackIndexCache(3 * a.Size);
        cache.Remember("a", a);
        cache.Remember("b", b);
        cache.Remember("c", c);
        var first = ObjectId.Parse(PackFixture.Blob(BitConverter.GetBytes(0)).Id);
        Assert.Equal(("a", a, a.FindOffset(first)), cache.Candidate(first, default));
        Assert.Same(b, cache.Find("b"));
        cache.Remember("d", d);
        Assert.Null(cache.Find("b"));
        Assert.Same(c, cache.Find("c"));
        Assert.Same(a, cache.Find("a"));
        cache.Remember("d", large);
        Assert.Same(large, cache.Find("d"));
        Assert.Null(cache.Find("c"));
        Assert.Same(a, cache.Find("a"));
        cache.Forget("d");
        cache.Remember("c", c);
        cache.Remember("b", b);
        Assert.Same(a, cache.Find("a"));
        Assert.Throws<OperationCanceledException>(() => cache.Candidate(first, new CancellationToken(true)));

        // A pass through many previously unseen indexes cannot evict the
        // working set on every iteration. Only exact hits earn protection.
        for (int i = 0; i < 10; i++) cache.Remember($"scan-{i}", d);
        Assert.Same(a, cache.Find("a"));
        Assert.Null(cache.Find("c"));
        Assert.Null(cache.Find("b"));
        Assert.Same(d, cache.Find("scan-9"));
        cache.Forget("a");
        Assert.Null(cache.Candidate(first, default).Path);
    }

    [Theory]
    [InlineData("valid")]
    [InlineData("truncated")]
    [InlineData("trailing")]
    [InlineData("checksum")]
    public void DynamicBlockVerifiesTheEntireStream(string variant)
    {
        // A single dynamic block from zlib level 6. Pin the bytes so a
        // different compressor cannot silently select the fixed decoder.
        var data = Encoding.ASCII.GetBytes(string.Concat(Enumerable.Repeat(
            "alpha beta gamma delta epsilon zeta eta theta iota kappa lambda\n", 32)));
        var encoded = Convert.FromBase64String(
            "eJzty1EKwCAMA9D/naJXi1im2M7C/NrptccY5CMhEB4sGqTogtxwh1S1szXebvORL4/Matl9nhqIgBi8VFygp6enp6en/53fVRTiXw==");
        Assert.Equal(5, encoded[2] & 7);
        Assert.Equal(2048, data.Length);
        if (variant == "truncated") encoded = encoded[..^1];
        if (variant == "checksum") encoded[^1] ^= 1;
        if (variant == "trailing") encoded = [.. encoded, 0];
        var row = PackFixture.Blob(data);
        PackFixture.Write(Packs, false, [row], (file, _) =>
        {
            file.Write([0xb0, 0x80, 1]); // OBJ_BLOB, 2048 bytes
            file.Write(encoded);
        });
        if (variant == "valid")
            Verify(new PackStore(_objects.FullName, GitObjectFormat.Sha1), ObjectId.Parse(row.Id), data);
        else
            AssertCorrupt(row.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactLookupsResolveSharedLeadingWordsUsingEveryRemainingByte(bool sha256)
    {
        int width = sha256 ? 32 : 20;
        // Synthetic index names exercise long prefix ties independently
        // of the content verification performed when reading the pack.
        string Name(int i) => new string('a', width * 2 - 4) + i.ToString("x4", CultureInfo.InvariantCulture);
        var rows = Enumerable.Range(0, 257).Select(i => (Name(2 * i), "blob", new byte[] { 1 })).ToArray();
        string path = PackFixture.Write(Packs, sha256, rows);
        using var file = File.OpenHandle(Path.ChangeExtension(path, ".idx"));
        var index = new PackIndex(file, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1, 1024 * 1024, default);
        for (int i = 0; i < rows.Length; i++)
        {
            Assert.Equal(i, index.FindOrdinal(ObjectId.Parse(Name(2 * i))));
            Assert.Equal(-1, index.FindOrdinal(ObjectId.Parse(Name(2 * i + 1))));
        }
    }

    [Theory]
    [InlineData(false, 2048, 2)]
    [InlineData(true, 2048, 2)]
    [InlineData(false, 65568, 32)]
    [InlineData(true, 65568, 32)]
    public void LongAncestryLookupsCheckCollidingPrefixesAndMissingIds(bool sha256, int count, int run)
    {
        // The last ID for each prefix wins the hint. Runs of 32 force
        // both the backward scan and the binary search, including above
        // ordinal 65535. IDs within a run differ only in the last byte.
        string Name(int prefix, int tail) => prefix.ToString("x4", CultureInfo.InvariantCulture)
            + new string('a', sha256 ? 56 : 32) + tail.ToString("x4", CultureInfo.InvariantCulture);
        var rows = Enumerable.Range(0, count).Select(i => (Name(i / run, i % run), "blob", Array.Empty<byte>())).ToArray();
        // The index is the only input. Reuse an encoded empty blob.
        byte[] empty = [0x30, 0x78, 0x9c, 3, 0, 0, 0, 0, 1];
        // Pack order is the reverse of the name table.
        string path = PackFixture.Write(Packs, sha256, rows.Reverse().ToArray(), (s, _) => s.Write(empty));
        using var file = File.OpenHandle(Path.ChangeExtension(path, ".idx"));
        var index = new PackIndex(file, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1, 4 * 1024 * 1024, default);
        using (var ordered = new PackIndex.AncestryLookup())
        {
            // Change the stride within a prefix, reverse direction and
            // cross the pack boundary. A prediction must match every byte.
            foreach (int i in new[] { 1, 3, 5, 6, 7, 6, 5, 4, 3, 2, 1, 0 })
                Assert.Equal(i, ordered.Find(index, ObjectId.Parse(rows[i].Item1), out _));
            Assert.Equal(-1, ordered.Find(index, ObjectId.Parse(Name(0, run)), out _));
            for (int i = count - 1; i >= count - 16; i--)
                Assert.Equal(i, ordered.Find(index, ObjectId.Parse(rows[i].Item1), out _));
            Assert.Equal(-1, ordered.Find(index, ObjectId.Parse(Name(count / run - 1, run)), out _));
        }

        // Vary the stride so the prefix table and binary fallback are
        // exercised even when the index also supports physical order.
        using var lookup = new PackIndex.AncestryLookup();
        var order = Enumerable.Range(0, count).ToArray();
        new Random(2178).Shuffle(order);
        foreach (int i in order)
            Assert.Equal(i, lookup.Find(index, ObjectId.Parse(rows[i].Item1), out _));
        for (int i = 0; i < count / run; i++)
            Assert.Equal(-1, lookup.Find(index, ObjectId.Parse(Name(i, run)), out _));
        Assert.Equal(0, lookup.Find(index, ObjectId.Parse(Name(0, 0)), out _));
        Assert.Equal(-1, lookup.Find(index, ObjectId.Parse(Name(65535, 0)), out _));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void ReverseLookupChecksExactBoundariesInDenseAndSparseIndexes(bool sha256, bool sparse)
    {
        var random = new Random(774);
        var rows = Enumerable.Range(0, 257).Select(i =>
        {
            var bytes = new byte[sparse ? 300 : 40];
            random.NextBytes(bytes);
            return PackFixture.Blob(bytes, sha256);
        }).ToArray();
        string path = PackFixture.Write(Packs, sha256, rows);
        var format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1;
        using var file = File.OpenHandle(Path.ChangeExtension(path, ".idx"));
        var index = new PackIndex(file, format, 1024 * 1024, default);
        long length = new FileInfo(path).Length;
        long offset = 12;
        foreach (var row in rows)
        {
            var id = ObjectId.Parse(row.Id);
            Assert.Equal(offset, index.FindOffset(id));
            var (actual, end) = index.GetEntry(offset, length);
            Assert.Equal(id, actual);
            Assert.True(end > offset);
            Assert.Throws<InvalidDataException>(() => index.GetEntry(offset + 1, length));
            offset = end;
        }
        Assert.Equal(length - (sha256 ? 32 : 20), offset);
        Assert.Throws<InvalidDataException>(() => index.GetEntry(-1, length));
        Assert.Throws<InvalidDataException>(() => index.GetEntry(length, length));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReverseLookupBeyondSixteenBitsChecksTheExactOffset(bool sha256)
    {
        // Generate only the index. All two-byte name prefixes occur once.
        // Reverse physical order, use unaligned starts and leave empty blocks.
        const int count = 65536, names = 8 + 4 * 256;
        int width = sha256 ? 32 : 20;
        var format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1;
        int offsets = names + count * (width + 4);
        byte[] data = new byte[offsets + count * 4 + 2 * width];
        void Write(int p, int n) => BinaryPrimitives.WriteInt32BigEndian(data.AsSpan(p), n);
        Write(0, unchecked((int)0xff744f63));
        Write(4, 2);
        for (int i = 0; i < 256; i++) Write(8 + i * 4, (i + 1) * 256);
        static int Start(int i) => 12 + i * 19 + (i / 100) * 512;
        for (int i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt16BigEndian(data.AsSpan(names + i * width), (ushort)i);
            Write(names + count * width + 4 * i, ~i);
            Write(offsets + 4 * i, Start(count - 1 - i));
        }
        PackIndex Load()
        {
            if (sha256) SHA256.HashData(data.AsSpan(..^width), data.AsSpan(^width));
            else SHA1.HashData(data.AsSpan(..^width), data.AsSpan(^width));
            string path = Path.Combine(_objects.FullName, "test.idx");
            File.WriteAllBytes(path, data);
            using var file = File.OpenHandle(path);
            return new PackIndex(file, format, data.Length + count * 12, default);
        }

        long length = Start(count) + width;
        var index = Load();
        Assert.True(index.Size < data.Length + count * 12);
        using var lookup = new PackIndex.AncestryLookup();
        for (int i = 0; i < count; i++)
        {
            var (id, end) = index.GetEntry(Start(i), length);
            Assert.Equal(new ObjectId(data.AsSpan(names + (count - 1 - i) * width, width)), id);
            Assert.Equal(Start(i + 1), end);
            Assert.Equal(count - 1 - i, lookup.Find(index, id, out int rank));
            Assert.Equal(i, rank);
            Assert.Equal(Start(i), index.StartAt(rank));
            Assert.Equal(end, index.EndAt(rank, length));
        }
        foreach (long offset in new long[] { -1, 0, 11, 13, 16, Start(100) - 260, Start(count - 1) + 1, long.MaxValue })
            Assert.Throws<InvalidDataException>(() => index.GetEntry(offset, length));

        // A high bit references a missing 64-bit offset. A different offset
        // would force the sparse fallback, which must also reject the index.
        Write(offsets + 4 * (count - 1), int.MinValue);
        Assert.Throws<InvalidDataException>(Load);
        Write(offsets, int.MaxValue);
        Assert.Throws<InvalidDataException>(Load);
        Write(offsets + 4 * (count - 1), 12);
        var sparse = Load();
        long sparseLength = (long)int.MaxValue + width + 16;
        Assert.True(sparse.Size <= data.Length + count * 12);
        for (int i = 0; i < count - 1; i++)
        {
            var (id, end) = sparse.GetEntry(Start(i), sparseLength);
            Assert.Equal(new ObjectId(data.AsSpan(names + (count - 1 - i) * width, width)), id);
            Assert.Equal(i == count - 2 ? int.MaxValue : Start(i + 1), end);
        }
        Assert.Equal(sparseLength - width, sparse.GetEntry(int.MaxValue, sparseLength).End);
        Write(offsets, Start(count - 1));

        // Two starts in the same eight-byte bucket require an exact sort.
        // Identical offsets and an invalid first entry must still fail.
        Write(offsets + 4 * (count - 2), 13);
        Assert.Equal(13, Load().GetEntry(12, length).End);
        Write(offsets + 4 * (count - 2), 12);
        Assert.Throws<InvalidDataException>(Load);
        Write(offsets + 4 * (count - 2), Start(1));
        Write(offsets + 4 * (count - 1), 13);
        Assert.Throws<InvalidDataException>(Load);
    }

    [Fact]
    public void DuplicateDenseOffsetsFailEvenWithAValidIndexHash()
    {
        var rows = Enumerable.Range(0, 150)
            .Select(i => PackFixture.Blob(Encoding.ASCII.GetBytes($"Content {i:D4}"))).ToArray();
        var path = Path.ChangeExtension(PackFixture.Write(Packs, false, rows), ".idx");
        var data = File.ReadAllBytes(path);
        int start = 8 + 4 * 256 + rows.Length * 24;
        data.AsSpan(start, 4).CopyTo(data.AsSpan(start + 4));
        SHA1.HashData(data.AsSpan(..^20), data.AsSpan(^20));
        File.WriteAllBytes(path, data);
        AssertCorrupt(rows[0].Id);
    }

    [Theory]
    [InlineData(false, GitObjectKind.Commit)]
    [InlineData(true, GitObjectKind.Commit)]
    [InlineData(false, GitObjectKind.Blob)]
    [InlineData(true, GitObjectKind.Blob)]
    [InlineData(false, GitObjectKind.Tree)]
    [InlineData(true, GitObjectKind.Tree)]
    public void ReusedBasesStillCountTowardTheChainLimit(bool sha256, GitObjectKind kind)
    {
        // Each delta replaces two bytes with its sequence number.
        var type = kind.ToString().ToLowerInvariant();
        var rows = Enumerable.Range(0, 4097).Select(i =>
        {
            byte[] data = [(byte)(i >> 8), (byte)i];
            byte[] raw = [.. Encoding.ASCII.GetBytes(type + " 2\0"), .. data];
            var digest = sha256 ? SHA256.HashData(raw) : SHA1.HashData(raw);
            return (Id: Convert.ToHexStringLower(digest), Type: type, Data: data);
        }).ToArray();
        PackFixture.Write(Packs, sha256, rows, (file, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(file, (int)kind, rows[0].Data);
            // Force the last step out of the small-blob batch so its cached
            // base must include all levels already verified by that batch.
            else PackFixture.WriteEntry(file, 7, [2, 2, 2, .. rows[i].Data], Convert.FromHexString(rows[i - 1].Id),
                i == 4095 ? CompressionLevel.NoCompression : CompressionLevel.Fastest);
        });
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        var trees = kind == GitObjectKind.Tree ? new MetadataCache<ObjectId, PackStore.TreeBase>(4 * 1024 * 1024) : null;
        using var cursor = new PackStore.Cursor(store, treeBases: trees);
        using var root = cursor.TryRead(ObjectId.Parse(rows[0].Id), default);
        Assert.NotNull(root);
        using var limit = cursor.TryReadActiveOrCached(ObjectId.Parse(rows[4095].Id), default);
        Assert.NotNull(limit);
        Assert.Equal(kind, limit.Kind);
        Assert.Equal(rows[4095].Data, Assert.IsType<MemoryStream>(limit.Content).ToArray());
        var tooLong = ObjectId.Parse(rows[4096].Id);
        if (trees != null)
        {
            Assert.False(trees.IsEmpty);
            using var next = new PackStore.Cursor(store, treeBases: trees);
            Assert.Throws<NotSupportedException>(() => next.TryRead(tooLong, default));
        }
        else Assert.Throws<NotSupportedException>(() => cursor.TryReadActiveOrCached(tooLong, default));
        Assert.Throws<NotSupportedException>(() => store.TryRead(tooLong, default));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void FullVerificationHashesEveryVersionAcrossPrefixAndLengthChanges(bool sha256, bool corrupt)
    {
        byte[] source = new byte[4096];
        byte[][] versions = [source, [.. source[..^1], 1], [.. source[..^1], 2],
            [3, .. source[1..^1], 2], [3, .. source[1..^1], 2, 4], [3, .. source[1..^1], 5]];
        var rows = versions.Select(bytes => PackFixture.Blob(bytes, sha256)).ToArray();
        PackFixture.Write(Packs, sha256, rows, (file, i) =>
        {
            if (i == 0)
            {
                PackFixture.WriteEntry(file, 3, source);
                return;
            }
            byte[] program = i switch
            {
                1 => [0x80, 32, 0x80, 32, 0xb0, 255, 15, 1, (byte)(corrupt ? 9 : 1)],
                2 => [0x80, 32, 0x80, 32, 0xb0, 255, 15, 1, 2],
                3 => [0x80, 32, 0x80, 32, 1, 3, 0xb1, 1, 255, 15],
                4 => [0x80, 32, 0x81, 32, 0xa0, 16, 1, 4],
                _ => [0x81, 32, 0x80, 32, 0xb0, 255, 15, 1, 5]
            };
            PackFixture.WriteEntry(file, 7, program, Convert.FromHexString(rows[i - 1].Id));
        });
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        var id = ObjectId.Parse(rows[^1].Id);
        if (corrupt)
            Assert.Throws<InvalidDataException>(() => store.TryRead(id, default));
        else
            Verify(store, id, versions[^1]);

        // The next delta overwrites the damaged byte. The tip is valid,
        // but asking for that intermediate itself must still check its ID.
        var normal = new PackStore(_objects.FullName, id.Format, fullVerification: false);
        using var cursor = new PackStore.Cursor(normal);
        using var first = cursor.TryRead(ObjectId.Parse(rows[0].Id), default);
        using var tip = cursor.TryReadActiveOrCached(id, default);
        Assert.Equal(versions[^1], Assert.IsType<MemoryStream>(tip!.Content).ToArray());
        var middle = ObjectId.Parse(rows[1].Id);
        if (corrupt)
            Assert.Throws<InvalidDataException>(() => cursor.TryReadActiveOrCached(middle, default));
        else
        {
            using var obj = cursor.TryReadActiveOrCached(middle, default);
            Assert.Equal(versions[1], Assert.IsType<MemoryStream>(obj!.Content).ToArray());
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void LargeDeltaPrefixCanGrowShrinkAndRestartWithoutSkippingVerification(bool sha256, bool corrupt)
    {
        int[] positions = [65535, 65535, 32768, 65535, 0, 65535, 65535];
        var source = new byte[65536];
        new Random(531).NextBytes(source);
        var rows = new List<(string Id, string Type, byte[] Data)> { PackFixture.Blob(source, sha256) };
        foreach (int position in positions)
        {
            var next = rows[^1].Data.ToArray();
            next[position] ^= (byte)rows.Count;
            rows.Add(PackFixture.Blob(next, sha256));
        }
        PackFixture.Write(Packs, sha256, rows, (file, i) =>
        {
            if (i == 0)
            {
                PackFixture.WriteEntry(file, 3, source);
                return;
            }
            int position = positions[i - 1];
            byte value = rows[i].Data[position];
            // Version four overwrites the corrupt byte, so checking only
            // the final ID would wrongly accept this chain.
            if (i == 2 && corrupt) value ^= 64;
            byte[] edit = position switch
            {
                0 => [1, value, 0xb1, 1, 255, 255],
                32768 => [0xa0, 128, 1, value, 0xb3, 1, 128, 255, 127],
                _ => [0xb0, 255, 255, 1, value]
            };
            PackFixture.WriteEntry(file, 7, [128, 128, 4, 128, 128, 4, .. edit],
                Convert.FromHexString(rows[i - 1].Id));
        });
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        var tip = ObjectId.Parse(rows[^1].Id);
        if (corrupt) Assert.Throws<InvalidDataException>(() => store.TryRead(tip, default));
        else Verify(store, tip, rows[^1].Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeltaHashRestartsWhenTheBasisCrossesTheSpillLimitAndReturns(bool sha256)
    {
        // The first and last edits share a prefix length, but the spilled
        // version changes the first byte of that prefix.
        var source = new byte[1 << 20];
        byte[] first = [.. source.AsSpan(0, source.Length - 1), 1];
        byte[] spilled = [2, .. first.AsSpan(1), 3];
        byte[] restored = [.. spilled.AsSpan(0, source.Length - 1), 4];
        byte[] final = [.. restored.AsSpan(0, source.Length - 1), 5];
        byte[][] versions = [source, first, spilled, restored, final];
        var rows = versions.Select(bytes => PackFixture.Blob(bytes, sha256)).ToArray();
        PackFixture.Write(Packs, sha256, rows, (file, i) =>
        {
            if (i == 0)
            {
                PackFixture.WriteEntry(file, 3, source);
                return;
            }
            // [128, 128, 64] encodes 1 MiB. Copy the first or last 1 MiB minus one byte.
            byte[] program = i switch
            {
                2 => [128, 128, 64, 129, 128, 64, 1, 2, 0xf1, 1, 255, 255, 15, 1, 3],
                3 => [129, 128, 64, 128, 128, 64, 0xf0, 255, 255, 15, 1, 4],
                _ => [128, 128, 64, 128, 128, 64, 0xf0, 255, 255, 15, 1, versions[i][^1]]
            };
            PackFixture.WriteEntry(file, 7, program, Convert.FromHexString(rows[i - 1].Id));
        });
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        using var large = store.TryRead(ObjectId.Parse(rows[2].Id), default);
        Assert.NotNull(large);
        Assert.IsType<FileStream>(large.Content);
        Verify(store, ObjectId.Parse(rows[^1].Id), final);
    }

    [Theory]
    [InlineData(-1, false)]
    [InlineData(1, false)]
    [InlineData(-1, true)]
    [InlineData(1, true)]
    public void SustainedAncestryReadsExtendTheWindowOnlyUntilTheNextJump(int direction, bool ordinaryRead)
    {
        var bytes = new byte[5 * 1024 * 1024];
        new Random(582).NextBytes(bytes);
        string path = Path.Combine(_objects.FullName, "walk.pack");
        File.WriteAllBytes(path, bytes);
        using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        using var reader = new PackReader(file, bytes.Length);
        int start = bytes.Length / 2;
        reader.SeekCommit(start, start + 300);
        File.Move(path, path + ".old");
        File.WriteAllBytes(path, "replacement"u8.ToArray());

        for (int i = 1; i <= 8; i++)
        {
            start += direction * (i == 1 ? 300 : 16384);
            reader.SeekCommit(start, start + 300);
            Assert.True(reader.BufferedEntry(start, start + 300).SequenceEqual(bytes.AsSpan(start, 300)));
            int ahead = start + direction * 65536;
            var next = reader.BufferedEntry(ahead, ahead + 300);
            if (i < 8) Assert.True(next.IsEmpty);
            else Assert.True(next.SequenceEqual(bytes.AsSpan(ahead, 300)));
            Assert.Equal(start, reader.Position);
        }

        if (ordinaryRead)
        {
            reader.Position = 50000;
            Assert.True(reader.Peek(300).SequenceEqual(bytes.AsSpan(50000, 300)));
        }
        else reader.SeekCommit(50000, 50300);
        Assert.True(reader.BufferedEntry(100000, 100300).IsEmpty);
        int nextStart = ordinaryRead ? 59000 : 50300;
        reader.SeekCommit(nextStart, nextStart + 300);
        Assert.True(reader.BufferedEntry(nextStart, nextStart + 300).SequenceEqual(bytes.AsSpan(nextStart, 300)));
        Assert.True(reader.BufferedEntry(100000, 100300).IsEmpty);
    }

    [Theory]
    [InlineData(15)]
    [InlineData(16)]
    [InlineData(2047)]
    [InlineData(2048)]
    public void BufferedAncestryReservesAProbeByteAcrossHeaderSizes(int length)
    {
        var bytes = new byte[length];
        new Random(142).NextBytes(bytes);
        byte[] raw = [.. Encoding.ASCII.GetBytes(FormattableString.Invariant($"commit {length}\0")), .. bytes];
        string name = Convert.ToHexStringLower(SHA1.HashData(raw));
        var blob = PackFixture.Blob("another entry"u8.ToArray());
        PackFixture.Write(Packs, false, [(name, "commit", bytes), blob]);
        using var cursor = new PackStore.Cursor(new PackStore(_objects.FullName, GitObjectFormat.Sha1));
        using var other = cursor.TryRead(ObjectId.Parse(blob.Id), default);
        Assert.NotNull(other);
        var id = ObjectId.Parse(name);
        var scratch = new byte[length + 1];
        Assert.False(cursor.TryReadAncestry(id, scratch.AsSpan(0, length), null, -1, -1, out int read));
        Assert.Equal(0, read);
        Assert.True(cursor.TryReadAncestry(id, scratch, null, -1, -1, out read));
        Assert.Equal(length, read);
        Assert.True(scratch.AsSpan(0, read).SequenceEqual(bytes));
    }

    [Fact]
    public void ScatteredCommitReadsBufferOnlySmallPacksOnTheOriginalHandle()
    {
        const int limit = 4 * 1024 * 1024;
        var bytes = new byte[limit + 1];
        new Random(764).NextBytes(bytes);
        var path = Path.Combine(_objects.FullName, "scattered.pack");
        foreach (int length in new[] { limit, limit + 1 })
        {
            File.WriteAllBytes(path, bytes.AsSpan(0, length));
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using var reader = new PackReader(file, length);
            reader.SeekCommit(12, 100);
            File.Move(path, path + length);
            File.WriteAllBytes(path, "new contents"u8.ToArray());

            // A nearby refill between jumps keeps the small window.
            for (int i = 0; i < 200; i++)
            {
                int start = i % 2 == 0 ? 50000 : 180000;
                reader.SeekCommit(start, start + 300);
                reader.SeekCommit(start + 300, start + 600);
                Assert.True(reader.Peek(300).SequenceEqual(bytes.AsSpan(start + 300, 300)));
            }
            Assert.True(reader.Peek(32768).IsEmpty);

            for (int i = 0; i < 200; i++)
            {
                int start = (i % 2 == 0 ? 180000 : 50000) + 71 * i;
                reader.SeekCommit(start, start + 300);
                Assert.True(reader.Peek(300).SequenceEqual(bytes.AsSpan(start, 300)));
                if (i == 0) Assert.True(reader.Peek(32768).IsEmpty);
            }

            reader.SeekCommit(12, 100);
            if (length == limit)
                Assert.True(reader.Peek(32768).SequenceEqual(bytes.AsSpan(12, 32768)));
            else
                Assert.True(reader.Peek(32768).IsEmpty);
            reader.SeekCommit(length - 100, length);
            Assert.True(reader.Peek(100).SequenceEqual(bytes.AsSpan(length - 100, 100)));
            Assert.Throws<EndOfStreamException>(() => reader.SeekCommit(length - 1, length + 1));
        }
    }

    [Fact]
    public void BufferingAScatteredPackRejectsATruncatedTail()
    {
        string path = Path.Combine(_objects.FullName, "short.pack");
        File.WriteAllBytes(path, new byte[120000]);
        using var file = File.OpenHandle(path);
        using var reader = new PackReader(file, 120001);
        // Every requested entry is present. Reading the entire pack must
        // still fail if the file ends before the advertised length.
        Assert.Throws<EndOfStreamException>(() =>
        {
            for (int i = 0; i < 100; i++)
            {
                int start = i % 2 == 0 ? 30000 : 80000;
                reader.SeekCommit(start, start + 200);
            }
        });
    }

    [Fact]
    public void CommitWindowCoversAdjacentAndDistantEntriesInEitherDirection()
    {
        var bytes = new byte[130123];
        new Random(4279).NextBytes(bytes);
        string path = Path.Combine(_objects.FullName, "walk.pack");
        File.WriteAllBytes(path, bytes);
        using var file = File.OpenHandle(path);
        using var reader = new PackReader(file, bytes.Length);
        using var snapshot = new PackReader(bytes);
        (int Start, int Length)[] entries =
        [
            (60000, 217), (59700, 300), (59400, 300), (45600, 1400), (41600, 4000),
            (98000, 168), (98168, 199), (112000, 1200), (112100, 19), (120000, 10123),
            (12, 16384), (16396, 16385), (32781, 16383), (130120, 3), (0, 1)
        ];
        foreach (var pack in new[] { reader, snapshot })
        foreach (var (start, length) in entries.Concat(entries.Reverse()))
        {
            pack.SeekCommit(start, start + length);
            Assert.Equal(start, pack.Position);
            Assert.Equal(bytes[start], pack.ReadByte());
            Assert.True(pack.Peek(length - 1).SequenceEqual(bytes.AsSpan(start + 1, length - 1)));
        }
        Assert.Throws<EndOfStreamException>(() => reader.SeekCommit(bytes.Length - 1, bytes.Length + 1));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PackWindowsSupportBothDirectionsAndShortFinalWindows(bool sha256)
    {
        var random = new Random(932);
        var rows = new[] { 1, 20000, 512, 122000, 13, 4096 }.Select(size =>
        {
            var bytes = new byte[size];
            random.NextBytes(bytes);
            return PackFixture.Blob(bytes, sha256);
        }).ToArray();
        PackFixture.Write(Packs, sha256, rows);
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        using var cursor = new PackStore.Cursor(store);
        foreach (var row in rows.Concat(rows.Reverse()))
        {
            var id = ObjectId.Parse(row.Id);
            using var obj = cursor.TryReadActiveOrCached(id, default) ?? cursor.TryRead(id, default);
            Assert.NotNull(obj);
            using var output = new MemoryStream();
            obj.Content.CopyTo(output);
            Assert.Equal(row.Data, output.ToArray());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void IndependentRawReadsBypassTheSmallPackSnapshot(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: true);
        var reader = Repository.Open(fixture.DirectoryPath);
        var tip = reader.ReadCommit(ObjectId.Parse(fixture.TipId));
        var pack = Directory.GetFiles(Path.Combine(fixture.DirectoryPath, "objects", "pack"), "*.pack").Single();
        File.WriteAllBytes(pack, [0]);
        Assert.Throws<InvalidDataException>(() => reader.ReadObject(tip.TreeId));
        Assert.Equal(fixture.BlobId, reader.FindEntry(tip.Id, new GitPath(ReaderFixture.FilePath))!.Value.Id.ToString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void WalkRetainsItsPackAcrossPruningAndDiscoversNewPacks(bool sha256, bool allParents)
    {
        using var source = new ReaderFixture(sha256, packed: false);
        using var repo = new ReaderFixture(sha256, packed: false, empty: true);
        var directory = Path.Combine(repo.DirectoryPath, "objects", "pack");
        // Exceed the repository's snapshot limit so only the traversal's
        // live handle can reach the second commit after the unlink.
        var padding = new byte[80000];
        new Random(157).NextBytes(padding);
        var pack = PackFixture.Write(directory, sha256, source.Objects
            .Where(o => o.Id == source.TipId || o.Id == source.TaggedCommitId)
            .Append(PackFixture.Blob(padding, sha256)).ToArray());
        var reader = Repository.Open(repo.DirectoryPath);
        var tip = ObjectId.Parse(source.TipId);
        using var walk = (allParents ? reader.WalkHistory(tip) : reader.WalkFirstParent(tip, 4)).GetEnumerator();
        Assert.True(walk.MoveNext());
        Assert.Equal(tip, walk.Current.Id);

        File.Delete(Path.ChangeExtension(pack, ".idx"));
        File.Delete(pack);
        Assert.Throws<GitObjectNotFoundException>(() => reader.ReadObject(tip));
        Assert.True(walk.MoveNext());
        Assert.Equal(source.TaggedCommitId, walk.Current.Id.ToString());

        PackFixture.Write(directory, sha256, [source.Objects.Single(o => o.Id == source.FirstCommitId)]);
        Assert.True(walk.MoveNext());
        Assert.Equal(source.FirstCommitId, walk.Current.Id.ToString());
        Assert.False(walk.MoveNext());
    }

    [Theory]
    [InlineData(null)]
    [InlineData(GitHistoryOrder.Time)]
    [InlineData(GitHistoryOrder.Topological)]
    public void CancellingAPartialWalkClosesThePack(GitHistoryOrder? order)
    {
        using var fixture = new ReaderFixture(false, packed: true);
        var repo = Repository.Open(fixture.DirectoryPath);
        using var stop = new CancellationTokenSource();
        var tip = ObjectId.Parse(fixture.TipId);
        using var walk = (order.HasValue ? repo.WalkHistory(tip, order.Value, stop.Token)
            : repo.WalkFirstParent(tip, 3, stop.Token)).GetEnumerator();
        Assert.True(walk.MoveNext());
        stop.Cancel();
        Assert.Throws<OperationCanceledException>(() => walk.MoveNext());
        var pack = Directory.GetFiles(Path.Combine(fixture.DirectoryPath, "objects", "pack"), "*.pack").Single();
        using var exclusive = File.Open(pack, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ResolvesAMixedChainWithLargeOffsetsAndSparseCopyFields(bool sha256)
    {
        byte[] basis = new byte[131072];
        for (int i = 0; i < basis.Length; i++) basis[i] = (byte)(i ^ (i >> 9) ^ (i >> 15));
        var middle = basis[65536..];
        byte[] tip = [.. middle.AsSpan(256), (byte)'!'];
        var rows = new[]
        {
            PackFixture.Blob(tip, sha256), PackFixture.Blob(basis, sha256), PackFixture.Blob(middle, sha256)
        };
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        Assert.Null(store.TryRead(ObjectId.Parse(rows[0].Id), default));

        long start = 0;
        PackFixture.Write(Packs, sha256, rows, (file, i) =>
        {
            switch (i)
            {
                case 0:
                    // Forward REF_DELTA. Copy 0xff00 bytes from offset 0x100, then add '!'.
                    PackFixture.WriteEntry(file, 7, [128, 128, 4, 129, 254, 3, 0xa2, 1, 255, 1, 33],
                        Convert.FromHexString(rows[2].Id));
                    break;
                case 1:
                    start = file.Position;
                    PackFixture.WriteEntry(file, 3, basis);
                    break;
                case 2:
                    // OFS_DELTA. Implicit 64 KiB copy from 0x10000.
                    long distance = file.Position - start;
                    var offset = new Stack<byte>();
                    offset.Push((byte)(distance & 127));
                    while ((distance >>= 7) != 0)
                        offset.Push((byte)(128 | (--distance & 127)));
                    PackFixture.WriteEntry(file, 6, [128, 128, 8, 128, 128, 4, 0x84, 1], offset.ToArray());
                    break;
            }
        }, largeOffsets: true);

        foreach (var row in rows)
        {
            var id = ObjectId.Parse(row.Id);
            Assert.Equal(id, Assert.Single(store.Find(row.Id[..7], default)));
            Verify(store, id, row.Data);
        }
    }

    [Theory]
    [InlineData("020490030164")] // wrong base size
    [InlineData("030390030164")] // overrun
    [InlineData("030590030164")] // underrun
    [InlineData("03049003016400")] // extra instruction
    [InlineData("030400")] // reserved opcode
    [InlineData("03049101030164")] // copy past base end
    [InlineData("03040461626364", true)] // valid output, corrupt intermediate object
    [InlineData("0304900301")] // short insert
    [InlineData("0304ff")] // short copy operands
    [InlineData("80808080808080808000")] // overflow
    public void RejectsBadDeltaProgramsAndBases(string hex, bool corruptBase = false)
    {
        var rows = new[] { PackFixture.Blob("abc"u8.ToArray()), PackFixture.Blob("abcd"u8.ToArray()) };
        PackFixture.Write(Packs, false, rows, (file, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(file, 3, corruptBase ? "xyz"u8.ToArray() : rows[0].Data);
            else PackFixture.WriteEntry(file, 7, Convert.FromHexString(hex), Convert.FromHexString(rows[0].Id));
        });
        AssertCorrupt(rows[1].Id);
    }

    [Theory]
    [InlineData("cycle")]
    [InlineData("missing")]
    [InlineData("outside")]
    [InlineData("interior")]
    [InlineData("distance overflow")]
    public void RejectsInvalidReferences(string corruption)
    {
        var rows = new[] { PackFixture.Blob([0]), PackFixture.Blob([1]) };
        PackFixture.Write(Packs, false, rows, (file, i) =>
        {
            byte[] delta = [1, 1, 1, (byte)i];
            if (i == 0 || corruption == "cycle")
                PackFixture.WriteEntry(file, 7, delta, Convert.FromHexString(rows[1 - i].Id));
            else if (corruption == "missing")
                PackFixture.WriteEntry(file, 7, delta, new byte[20]);
            else
                PackFixture.WriteEntry(file, 6, delta, corruption switch
                {
                    "outside" => [127],
                    "interior" => [1],
                    _ => Enumerable.Repeat((byte)255, 12).ToArray()
                });
        });
        AssertCorrupt(rows[0].Id);
    }

    [Theory]
    [InlineData("reserved type")]
    [InlineData("size overflow")]
    [InlineData("truncated")]
    [InlineData("trailing")]
    [InlineData("short")]
    [InlineData("long")]
    [InlineData("wrong hash")]
    public void RejectsBadPackedBytesEvenWithMatchingPackTrailer(string corruption)
    {
        var row = PackFixture.Blob([0]);
        PackFixture.Write(Packs, false, [row], (file, _) =>
        {
            PackFixture.WriteEntry(file, corruption == "reserved type" ? 5 : 3,
                corruption == "wrong hash" ? [1] : row.Data);
            switch (corruption)
            {
                case "truncated":
                    file.SetLength(file.Length - 1);
                    break;
                case "trailing":
                    file.WriteByte(0);
                    break;
                case "short" or "long":
                    file.Position = 12;
                    file.WriteByte(corruption == "short" ? (byte)0x32 : (byte)0x30);
                    file.Position = file.Length;
                    break;
                case "size overflow":
                    file.Position = 12;
                    file.Write([0xb0, 255, 255, 255, 255, 255, 255, 255, 255, 8]);
                    file.Position = file.Length;
                    break;
            }
        });
        AssertCorrupt(row.Id);
    }

    [Theory]
    [InlineData("pack count")]
    [InlineData("pack trailer")]
    [InlineData("pack signature")]
    [InlineData("index checksum")]
    [InlineData("fan-out")]
    [InlineData("large offset")]
    [InlineData("index truncation")]
    public void RejectsBadIndexOrMismatchedPack(string corruption)
    {
        var row = PackFixture.Blob([]);
        string path = PackFixture.Write(Packs, false, [row]);
        bool pack = corruption.StartsWith("pack", StringComparison.Ordinal);
        if (!pack) path = Path.ChangeExtension(path, ".idx");
        var bytes = File.ReadAllBytes(path);
        switch (corruption)
        {
            case "pack count": bytes[11]++; break;
            case "pack trailer" or "index checksum": bytes[^1]++; break;
            case "pack signature": bytes[0]++; break;
            case "fan-out": bytes[11] = 1; break;
            case "large offset": bytes[8 + 1024 + 20 + 4] = 128; break;
            case "index truncation": bytes = bytes[..32]; break;
        }
        if (!pack && corruption != "index checksum")
            SHA1.HashData(bytes.AsSpan(..^20), bytes.AsSpan(^20));
        File.WriteAllBytes(path, bytes);
        AssertCorrupt(row.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NegativeScansStillFindNewNamesAndRecheckReplacedIndexes(bool sha256)
    {
        var format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1;
        var first = PackFixture.Blob("first"u8.ToArray(), sha256);
        var second = PackFixture.Blob("second"u8.ToArray(), sha256);
        var third = PackFixture.Blob("third"u8.ToArray(), sha256);
        string path = PackFixture.Write(Packs, sha256, [first]);
        var old = DateTime.UtcNow.AddMinutes(-1);
        Directory.SetLastWriteTimeUtc(Packs, old);
        var stamp = Directory.GetLastWriteTimeUtc(Packs);
        var reader = new PackStore(_objects.FullName, format, fullVerification: false);
        var strict = new PackStore(_objects.FullName, format, fullVerification: true);
        var id = ObjectId.Parse(second.Id);
        Assert.Null(reader.TryRead(id, default));
        Assert.Null(reader.TryRead(id, default));
        Assert.Null(strict.TryRead(id, default));
        Assert.Throws<OperationCanceledException>(() => reader.TryRead(id, new CancellationToken(true)));

        PackFixture.Write(Packs, sha256, [second]);
        Directory.SetLastWriteTimeUtc(Packs, stamp);
        Verify(reader, id, second.Data);

        id = ObjectId.Parse(third.Id);
        Assert.Null(reader.TryRead(id, default));
        string replacement = PackFixture.Write(Packs, sha256, [third]);
        File.Move(replacement, path, true);
        string index = Path.ChangeExtension(path, ".idx");
        File.Move(Path.ChangeExtension(replacement, ".idx"), index, true);
        File.SetLastWriteTimeUtc(index, old.AddSeconds(3));
        Directory.SetLastWriteTimeUtc(Packs, stamp.AddSeconds(2));
        Verify(reader, id, third.Data);

        var missing = ObjectId.Parse(PackFixture.Blob("missing"u8.ToArray(), sha256).Id);
        Assert.Null(strict.TryRead(missing, default));
        File.WriteAllBytes(index, [0]);
        Assert.Throws<InvalidDataException>(() => strict.TryRead(missing, default));
        Assert.Throws<InvalidDataException>(() => reader.TryRead(id, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedMissesNoticeNewPacksAndChangedOrCorruptIndexes(bool sha256)
    {
        var first = PackFixture.Blob("first"u8.ToArray(), sha256);
        var next = PackFixture.Blob("next"u8.ToArray(), sha256);
        string path = PackFixture.Write(Packs, sha256, [first]);
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        var id = ObjectId.Parse(next.Id);
        Assert.Null(store.TryRead(id, default));
        Assert.Null(store.TryRead(id, default));
        string added = PackFixture.Write(Packs, sha256, [next]);
        Verify(store, id, next.Data);
        File.Delete(added);
        File.Delete(Path.ChangeExtension(added, ".idx"));
        Assert.Null(store.TryRead(id, default));
        string replacement = PackFixture.Write(Packs, sha256, [first, next]);
        File.Move(replacement, path, true);
        var index = Path.ChangeExtension(path, ".idx");
        File.Move(Path.ChangeExtension(replacement, ".idx"), index, true);
        Verify(store, id, next.Data);
        var absent = ObjectId.Parse(PackFixture.Blob("absent"u8.ToArray(), sha256).Id);
        File.WriteAllBytes(index, [0]);
        Assert.Throws<InvalidDataException>(() => store.TryRead(absent, default));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepeatedMissesCheckSameLengthIndexReplacementsAndSkipUnrelatedEntries(bool sha256)
    {
        var before = PackFixture.Blob("before"u8.ToArray(), sha256);
        var after = PackFixture.Blob("after"u8.ToArray(), sha256);
        string pack = PackFixture.Write(Packs, sha256, [before]);
        string index = Path.ChangeExtension(pack, ".idx");
        var stamp = File.GetLastWriteTimeUtc(index);
        var length = new FileInfo(index).Length;
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        var wanted = ObjectId.Parse(after.Id);
        Directory.CreateDirectory(Path.Combine(Packs, "pack-unrelated.idx"));
        File.WriteAllBytes(Path.Combine(Packs, "pack-temp.idx.lock"), [0]);
        Assert.Null(store.TryRead(wanted, default));
        Assert.Null(store.TryRead(wanted, default));

        string replacement = PackFixture.Write(Packs, sha256, [after]);
        File.Move(replacement, pack, true);
        File.Move(Path.ChangeExtension(replacement, ".idx"), index, true);
        Assert.Equal(length, new FileInfo(index).Length);
        File.SetLastWriteTimeUtc(index, stamp.AddMinutes(1));
        Verify(store, wanted, after.Data);
    }

    [Theory]
    [InlineData(false, "remove")]
    [InlineData(true, "remove")]
    [InlineData(false, "replace")]
    [InlineData(true, "replace")]
    [InlineData(false, "corrupt")]
    [InlineData(true, "corrupt")]
    public void EvictedIndexLocationIsOnlyAHint(bool sha256, string change)
    {
        var first = PackFixture.Blob("cold"u8.ToArray(), sha256);
        var second = PackFixture.Blob("hot"u8.ToArray(), sha256);
        var extra = PackFixture.Blob("extra"u8.ToArray(), sha256);
        var cold = ObjectId.Parse(first.Id);
        var hot = ObjectId.Parse(second.Id);
        var cache = new PackIndexCache(1600); // One small index fits.
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1, cache);
        PackFixture.Write(Packs, sha256, [first]);
        Verify(store, cold, first.Data);
        string pack = PackFixture.Write(Packs, sha256, [second]);
        string index = Path.ChangeExtension(pack, ".idx");
        Verify(store, hot, second.Data);
        Verify(store, cold, first.Data);
        Assert.Null(cache.Find(index));
        Assert.Equal(index, cache.Candidate(hot, default).Path);
        Assert.Throws<OperationCanceledException>(() => store.TryRead(hot, new CancellationToken(true)));
        Verify(store, hot, second.Data);
        Verify(store, cold, first.Data);
        Assert.Null(cache.Find(index));

        if (change == "corrupt")
        {
            var bytes = File.ReadAllBytes(index);
            bytes[^1]++;
            File.WriteAllBytes(index, bytes);
            Assert.Throws<InvalidDataException>(() => store.TryRead(hot, default));
            return;
        }
        if (change == "remove")
        {
            File.Delete(pack);
            File.Delete(index);
        }
        else
        {
            string other = PackFixture.Write(Packs, sha256, [extra]);
            File.Move(other, pack, true);
            File.Move(Path.ChangeExtension(other, ".idx"), index, true);
        }
        Assert.Null(store.TryRead(hot, default));
        PackFixture.Write(Packs, sha256, [second, extra]);
        Verify(store, hot, second.Data);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConcurrentRawReadsRefreshIndexPathsAfterARepack(bool sha256)
    {
        var row = PackFixture.Blob("contents"u8.ToArray(), sha256);
        var other = PackFixture.Blob("second"u8.ToArray(), sha256);
        var id = ObjectId.Parse(row.Id);
        var format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1;
        var store = new PackStore(_objects.FullName, format, fullVerification: false);
        var path = PackFixture.Write(Packs, sha256, [row]);
        var index = Path.ChangeExtension(path, ".idx");
        Verify(store, id, row.Data);
        Parallel.For(0, 64, _ => Verify(store, id, row.Data));

        // Reuse the path with a different layout. A previous offset
        // belongs only to the index from which it was obtained.
        var replacement = PackFixture.Write(Packs, sha256, [other, row]);
        File.Move(replacement, path, true);
        File.Move(Path.ChangeExtension(replacement, ".idx"), index, true);
        Parallel.For(0, 64, i =>
        {
            if ((i & 1) == 0) Verify(store, id, row.Data);
            else Verify(store, ObjectId.Parse(other.Id), other.Data);
        });

        byte[] bytes = File.ReadAllBytes(index);
        // The trailer must still bind the index to the open pack.
        bytes[^(format.ByteLength() + 1)] ^= 1;
        File.WriteAllBytes(index, bytes);
        File.SetLastWriteTimeUtc(index, DateTime.UtcNow.AddMinutes(-2));
        Assert.Throws<InvalidDataException>(() => store.TryRead(id, default));
    }

    [Theory]
    [InlineData(false, 2048, false)]
    [InlineData(false, 2048, true)]
    [InlineData(true, 8192, false)]
    [InlineData(true, 8192, true)]
    public void RepeatedWholeBlobReadsCheckTheEntryAndReturnPrivateCopies(bool sha256, int length, bool strict)
    {
        var bytes = new byte[length];
        new Random(217).NextBytes(bytes);
        var row = PackFixture.Blob(bytes, sha256);
        string pack = PackFixture.Write(Packs, sha256, [row]);
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1,
            fullVerification: strict);
        var id = ObjectId.Parse(row.Id);
        for (int i = 0; i < 4; i++)
        {
            using var obj = store.TryRead(id, default);
            Assert.NotNull(obj);
            var buffer = Assert.IsType<MemoryStream>(obj.Content).GetBuffer();
            Assert.Equal(bytes, buffer);
            buffer[0] ^= 1;
        }
        Assert.Throws<OperationCanceledException>(() => store.TryRead(id, new CancellationToken(true)));

        var original = File.ReadAllBytes(pack);
        var stamp = File.GetLastWriteTimeUtc(pack);
        foreach (int position in new[] { 12, original.Length / 2, original.Length - id.Format.ByteLength() - 1 })
        {
            var damaged = original.ToArray();
            damaged[position] ^= 16;
            File.WriteAllBytes(pack, damaged);
            File.SetLastWriteTimeUtc(pack, stamp);
            Assert.Throws<InvalidDataException>(() => store.TryRead(id, default));
            File.WriteAllBytes(pack, original);
            Verify(store, id, bytes);
        }
        File.Delete(pack);
        Assert.Null(store.TryRead(id, default));
    }

    [Theory]
    [InlineData(false, 4096)]
    [InlineData(false, 4097)]
    [InlineData(true, 4096)]
    [InlineData(true, 4097)]
    public void RepeatedDeltaReadsRequireTheCurrentHeaderBasisTrailerAndEndOfFile(bool sha256, int length)
    {
        var format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1;
        // Use stored blocks so a byte of extra input adds exactly one byte
        // to the pack. The delta copies just the first byte of the basis.
        static void Write(Stream stream, int entry, byte[] source, byte[] reference)
        {
            if (entry == 0)
                PackFixture.WriteEntry(stream, 3, source, level: CompressionLevel.NoCompression);
            else
                PackFixture.WriteEntry(stream, 7,
                    [(byte)(128 | (source.Length & 127)), (byte)(source.Length >> 7), 1, 0x90, 1],
                    reference, CompressionLevel.NoCompression);
        }

        using var sample = new MemoryStream();
        var data = new byte[4000];
        for (int i = 0; i < 2; i++) Write(sample, i, data, new byte[format.ByteLength()]);
        int overhead = 12 + (int)sample.Length - data.Length + format.ByteLength();
        var source = new byte[length - overhead];
        source[0] = 42;
        var basis = PackFixture.Blob(source, sha256);
        var tip = PackFixture.Blob([42], sha256);
        var path = PackFixture.Write(Packs, sha256, [basis, tip],
            (stream, i) => Write(stream, i, source, Convert.FromHexString(basis.Id)));
        var original = File.ReadAllBytes(path);
        Assert.Equal(length, original.Length);
        var stamp = File.GetLastWriteTimeUtc(path);
        var store = new PackStore(_objects.FullName, format, fullVerification: false);
        var id = ObjectId.Parse(tip.Id);
        for (int i = 0; i < 4; i++)
        {
            using var obj = store.TryRead(id, default);
            Assert.NotNull(obj);
            var bytes = Assert.IsType<MemoryStream>(obj.Content).GetBuffer();
            Assert.Equal(tip.Data, bytes);
            bytes[0] = 0;
        }

        void Reject(byte[] damaged)
        {
            File.WriteAllBytes(path, damaged);
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.Throws<InvalidDataException>(() => store.TryRead(id, default));
            File.WriteAllBytes(path, original);
            File.SetLastWriteTimeUtc(path, stamp);
            Verify(store, id, tip.Data);
        }

        foreach (int position in new[] { 0, length / 2, length - 1 })
        {
            var damaged = original.ToArray();
            damaged[position] ^= 1;
            Reject(damaged);
        }
        Reject(original[..^1]);
        Reject([.. original, 0]);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(false, false, false, true)]
    [InlineData(false, true, false, false)]
    [InlineData(false, true, false, true)]
    [InlineData(true, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, true, false, true)]
    [InlineData(false, false, true, false)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, true, false)]
    [InlineData(true, true, true, true)]
    public void RepeatedDeltaReadsRequireEveryCurrentByteAndOwnTheirBuffers(bool sha256, bool forward, bool spill, bool strict)
    {
        // Keep the encoded range below 1 MiB even when the result spills.
        var source = new byte[spill ? Scratch.MemoryLimit + 1 : 65536];
        new Random(217).NextBytes(source.AsSpan(0, 65536));
        var middle = source.ToArray();
        middle[^1] ^= 1;
        var tip = source.ToArray();
        tip[^1] ^= 2;
        var rows = new[] { source, middle, tip }.Select(b => PackFixture.Blob(b, sha256)).ToArray();
        int[] order = forward ? [2, 1, 0] : [0, 1, 2];
        var offsets = new int[3];
        string path = PackFixture.Write(Packs, sha256, order.Select(i => rows[i]).ToArray(), (file, pos) =>
        {
            int i = order[pos];
            offsets[i] = (int)file.Position;
            if (i == 0) PackFixture.WriteEntry(file, 3, source);
            else PackFixture.WriteEntry(file, 7,
                spill ? [129, 128, 64, 129, 128, 64, 0xc0, 16, 1, rows[i].Data[^1]] :
                [128, 128, 4, 128, 128, 4, 0xb0, 255, 255, 1, rows[i].Data[^1]],
                Convert.FromHexString(rows[i - 1].Id));
        });
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1,
            fullVerification: strict);
        var id = ObjectId.Parse(rows[^1].Id);
        for (int i = 0; i < 4; i++)
        {
            using var obj = store.TryRead(id, default);
            Assert.NotNull(obj);
            if (spill)
            {
                var file = Assert.IsType<FileStream>(obj.Content);
                Assert.Equal(tip.Length, file.Length);
                var bytes = new byte[tip.Length];
                file.ReadExactly(bytes);
                Assert.Equal(tip, bytes);
                file.Position = 0;
                file.WriteByte((byte)(bytes[0] ^ 1));
            }
            else
            {
                var bytes = Assert.IsType<MemoryStream>(obj.Content).GetBuffer();
                Assert.Equal(tip, bytes);
                bytes[0] ^= 1;
            }
        }

        var original = File.ReadAllBytes(path);
        var stamp = File.GetLastWriteTimeUtc(path);
        // Keep the index, length and pack trailer intact. Change the
        // basis, an overwritten intermediate, and the final program.
        foreach (int position in new[] { offsets[0] + 32768, offsets[1], offsets[2] })
        {
            var damaged = original.ToArray();
            damaged[position] ^= 16;
            File.WriteAllBytes(path, damaged);
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.Throws<InvalidDataException>(() => store.TryRead(id, default));
            File.WriteAllBytes(path, original);
            Verify(store, id, tip);
        }
        File.Delete(path);
        Assert.Null(store.TryRead(id, default));
        File.Delete(Path.ChangeExtension(path, ".idx"));
        PackFixture.Write(Packs, sha256, [rows[^1]]);
        Verify(store, id, tip);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullVerificationChecksTheLooseCopyBeforeAKnownPack(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var id = ObjectId.Parse(fixture.BlobId);
        var reader = Repository.Open(fixture.DirectoryPath);
        var strict = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        reader.ReadObject(id).Dispose();
        strict.ReadObject(id).Dispose();
        string wrong = fixture.WriteLoose("blob", "different"u8.ToArray());
        string Loose(string hex) => Path.Combine(fixture.DirectoryPath, "objects", hex[..2], hex[2..]);
        Directory.CreateDirectory(Path.GetDirectoryName(Loose(fixture.BlobId))!);
        File.Move(Loose(wrong), Loose(fixture.BlobId));

        using var packed = reader.ReadObject(id);
        Assert.Equal(ReaderFixture.FileContent, ((MemoryStream)packed.Content).ToArray());
        Assert.Throws<InvalidDataException>(() => strict.ReadObject(id));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AStalePackHintStillFindsAnUnpackedObject(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var id = ObjectId.Parse(fixture.BlobId);
        var reader = Repository.Open(fixture.DirectoryPath);
        using var first = reader.ReadObject(id);
        var dir = Path.Combine(fixture.DirectoryPath, "objects", "pack");
        Assert.Equal(fixture.BlobId, fixture.WriteLoose("blob", ReaderFixture.FileContent));
        foreach (var file in Directory.GetFiles(dir)) File.Delete(file);
        using var next = reader.ReadObject(id);
        Assert.Equal(id, next.Id);
        Assert.Equal(ReaderFixture.FileContent, ((MemoryStream)next.Content).ToArray());
        var loose = Path.Combine(fixture.DirectoryPath, "objects", fixture.BlobId[..2], fixture.BlobId[2..]);
        File.Delete(loose);
        Assert.Throws<GitObjectNotFoundException>(() => reader.ReadObject(id));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void WarmIndexHitReopensStorageAndFallsBackAfterRepacking(bool sha256, bool strict)
    {
        var row = PackFixture.Blob("contents"u8.ToArray(), sha256);
        var other = PackFixture.Blob("second"u8.ToArray(), sha256);
        var id = ObjectId.Parse(row.Id);
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1,
            fullVerification: strict);
        string first = PackFixture.Write(Packs, sha256, [row]);
        Verify(store, id, row.Data);
        Verify(store, id, row.Data);
        string replacement = PackFixture.Write(Packs, sha256, [other, row]);
        File.Delete(first);
        Verify(store, id, row.Data);
        File.Delete(Path.ChangeExtension(first, ".idx"));
        Verify(store, id, row.Data);
        File.WriteAllBytes(Path.ChangeExtension(replacement, ".idx"), [1]);
        Assert.Throws<InvalidDataException>(() => store.TryRead(id, default));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void AlternatingIntermediateSizesNeverExposeScratchBuffers(bool sha256, bool corrupt)
    {
        var rows = Enumerable.Range(0, 12).Select(i =>
        {
            var bytes = new byte[16384 + i];
            for (int j = 0; j < i; j++) bytes[16384 + j] = (byte)(j + 1);
            return PackFixture.Blob(bytes, sha256);
        }).ToArray();
        PackFixture.Write(Packs, sha256, rows, (file, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(file, 3, rows[0].Data);
            else
            {
                // Add a byte to a growing base. At step 6 check a bad
                // intermediate hash before any later copy can hide it.
                byte previous = (byte)(i - 1);
                byte value = (byte)(corrupt && i == 6 ? 42 : i);
                PackFixture.WriteEntry(file, 7,
                    [(byte)(128 + previous), 128, 1, (byte)(128 + i), 128, 1, 0xb0, previous, 64, 1, value],
                    Convert.FromHexString(rows[i - 1].Id));
            }
        });
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        var tip = ObjectId.Parse(rows[^1].Id);
        if (corrupt)
        {
            Assert.Throws<InvalidDataException>(() => store.TryRead(tip, default));
            return;
        }
        using var first = store.TryRead(tip, default)!;
        var stream = Assert.IsType<MemoryStream>(first.Content);
        Assert.Equal(rows[^1].Data.Length, stream.GetBuffer().Length);
        stream.GetBuffer()[0] = 17;
        Verify(store, tip, rows[^1].Data);
        Assert.Equal(17, stream.ReadByte());
    }

    [Fact]
    public void LongChainIsIterativeAndCancellable()
    {
        var rows = Enumerable.Range(0, 1000).Select(i => PackFixture.Blob([(byte)(i >> 8), (byte)i])).ToArray();
        PackFixture.Write(Packs, false, rows, (file, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(file, 3, rows[0].Data);
            else PackFixture.WriteEntry(file, 7, [2, 2, 2, .. rows[i].Data], Convert.FromHexString(rows[i - 1].Id));
        });
        var store = new PackStore(_objects.FullName, GitObjectFormat.Sha1);
        var id = ObjectId.Parse(rows[^1].Id);
        Assert.Throws<OperationCanceledException>(() => store.TryRead(id, new CancellationToken(true)));
        Verify(store, id, rows[^1].Data);
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReopensPacksReplacedByGitWithEachDeltaEncoding(bool sha256)
    {
        using var repo = new ReaderFixture(sha256, packed: false, empty: true);
        var objects = Path.Combine(repo.DirectoryPath, "objects");
        var packs = Path.Combine(objects, "pack");
        var rows = Enumerable.Range(0, 12).Select(i =>
        {
            byte[] bytes = new byte[16384];
            bytes[i * 1000] = 1;
            return PackFixture.Blob(bytes, sha256);
        }).ToArray();
        PackFixture.Write(packs, sha256, rows);
        foreach (var row in rows)
            File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs", "tags", row.Id[..8]), row.Id + "\n");

        var store = new PackStore(objects, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        using var held = store.TryRead(ObjectId.Parse(rows[0].Id), default);
        Assert.NotNull(held);
        foreach (string mode in new[] { "false", "true" })
        {
            await GitCli.RunAsync(repo.DirectoryPath, "-c", $"repack.useDeltaBaseOffset={mode}", "repack", "-adf");
            var index = Assert.Single(Directory.GetFiles(packs, "*.idx"));
            var report = await GitCli.RunAsync(repo.DirectoryPath, "verify-pack", "-v", index);
            var delta = Encoding.ASCII.GetString(report).Split('\n')
                .Select(line => line.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                .First(fields => fields.Length == 7 && fields[1] == "blob");
            using var pack = File.OpenRead(Path.ChangeExtension(index, ".pack"));
            pack.Position = long.Parse(delta[4], CultureInfo.InvariantCulture);
            Assert.Equal(mode == "true" ? 6 : 7, (pack.ReadByte() >> 4) & 7);
            foreach (var row in rows)
                Verify(store, ObjectId.Parse(row.Id), row.Data);
        }
        Assert.Equal(1, held.Content.ReadByte());
    }

    private void AssertCorrupt(string id)
    {
        var store = new PackStore(_objects.FullName, GitObjectFormat.Sha1);
        Assert.Throws<InvalidDataException>(() => store.TryRead(ObjectId.Parse(id), default));
    }

    [Theory]
    [InlineData(4141, 12, 0, false)]
    [InlineData(4141, 16, 0, false)]
    [InlineData(4142, 33, 0, false)]
    [InlineData(4142, 33, 1, false)]
    [InlineData(4141, 31, 17, false)]
    [InlineData(4141, 33, 33, false)]
    [InlineData(8173, 33, 0, false)]
    [InlineData(8174, 17, 0, false)]
    [InlineData(4142, 17, 16, true)]
    [InlineData(4141, 17, 0, true)]
    public void ChecksEverySmallBlobDespiteSubsequentOverwrites(int size, int depth, int corrupt, bool sha256)
    {
        // Canonical messages with 4,141 and 4,142 payload bytes end at
        // positions 55 and 56 of a hash block. Every delta overwrites
        // byte zero, so a bad intermediate can lead to a correct tip.
        var rows = Enumerable.Range(0, depth + 1).Select(i =>
        {
            var bytes = new byte[size];
            bytes[0] = (byte)i;
            bytes[^1] = 123;
            return PackFixture.Blob(bytes, sha256);
        }).ToArray();
        PackFixture.Write(Packs, sha256, rows, (file, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(file, 3, rows[0].Data);
            else
            {
                byte lo = (byte)(128 | (size & 127)), hi = (byte)(size >> 7);
                int copy = size - 1;
                byte first = i == corrupt ? (byte)99 : (byte)i;
                PackFixture.WriteEntry(file, 7,
                    [lo, hi, lo, hi, 1, first, 0xb1, 1, (byte)copy, (byte)(copy >> 8)],
                    Convert.FromHexString(rows[i - 1].Id));
            }
        });
        var store = new PackStore(_objects.FullName, sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1);
        var tip = ObjectId.Parse(rows[^1].Id);
        if (corrupt != 0)
        {
            Assert.Throws<InvalidDataException>(() => store.TryRead(tip, default));
            return;
        }

        using var result = store.TryRead(tip, default)!;
        var stream = Assert.IsType<MemoryStream>(result.Content);
        Assert.Equal(size, stream.GetBuffer().Length);
        stream.GetBuffer()[0] = 99;
        Verify(store, tip, rows[^1].Data);
        Assert.Equal(99, stream.ReadByte());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LargeInstructionAfterSmallChangesChecksThePartialBatch(bool corrupt)
    {
        var rows = Enumerable.Range(0, 19).Select(i =>
        {
            var bytes = new byte[4096];
            bytes[0] = (byte)i;
            return PackFixture.Blob(bytes);
        }).ToArray();
        PackFixture.Write(Packs, false, rows, (file, i) =>
        {
            if (i == 0) PackFixture.WriteEntry(file, 3, rows[0].Data);
            else
            {
                // Step 15 exceeds the buffered instruction limit. It
                // overwrites a possible corruption from step 14.
                int inserted = i == 15 ? 512 : 1;
                var program = new List<byte> { 128, 32, 128, 32 };
                for (int j = 0; j < inserted; j += 64)
                {
                    int count = Math.Min(64, inserted - j);
                    program.Add((byte)count);
                    program.AddRange(rows[i].Data.AsSpan(j, count).ToArray());
                }
                if (corrupt && i == 14) program[5] = 99;
                int copy = 4096 - inserted;
                program.AddRange([0xb3, (byte)inserted, (byte)(inserted >> 8), (byte)copy, (byte)(copy >> 8)]);
                PackFixture.WriteEntry(file, 7, program.ToArray(), Convert.FromHexString(rows[i - 1].Id));
            }
        });
        var store = new PackStore(_objects.FullName, GitObjectFormat.Sha1);
        var tip = ObjectId.Parse(rows[^1].Id);
        if (corrupt) Assert.Throws<InvalidDataException>(() => store.TryRead(tip, default));
        else Verify(store, tip, rows[^1].Data);
    }

    private static void Verify(PackStore store, ObjectId id, byte[] data)
    {
        using var result = store.TryRead(id, default);
        Assert.NotNull(result);
        Assert.Equal(GitObjectKind.Blob, result.Kind);
        Assert.Equal(id, result.Id);
        Assert.Equal(data.Length, result.Length);
        var bytes = new byte[data.Length];
        result.Content.ReadExactly(bytes);
        Assert.Equal(data, bytes);
    }
}
