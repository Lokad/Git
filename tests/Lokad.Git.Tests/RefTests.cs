using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class RefTests
{
    [Theory]
    [InlineData(false, "main")]
    [InlineData(true, "refs/heads/main")]
    public void LooseRefReadsCheckEveryByteAfterWarmup(bool sha256, string name)
    {
        using var repo = new ReaderFixture(sha256, true);
        var reader = Repository.Open(repo.DirectoryPath);
        string heads = Directory.CreateDirectory(Path.Combine(repo.DirectoryPath, "refs", "heads")).FullName;
        string path = Path.Combine(heads, "main");
        var stamp = DateTime.UtcNow.AddMinutes(-2);
        foreach (var id in new[] { repo.TipId, repo.FirstCommitId, repo.TipId })
        {
            File.WriteAllText(path, id + " \t\r\n");
            File.SetLastWriteTimeUtc(path, stamp);
            Assert.Equal(id, reader.FindReference(name)!.Id.ToString());
            Assert.Equal(id, reader.FindReference(name)!.Id.ToString());
        }

        foreach (int length in new[] { 127, 128, 129, 16384 })
        {
            File.WriteAllText(path, repo.TipId.PadRight(length));
            Assert.Equal(repo.TipId, reader.FindReference(name)!.Id.ToString());
            File.AppendAllText(path, "x");
            Assert.Throws<InvalidDataException>(() => reader.FindReference(name));
        }
        File.WriteAllText(path, repo.TipId.PadRight(16385));
        Assert.Throws<InvalidDataException>(() => reader.FindReference(name));
        foreach (byte invalid in new byte[] { 0, 0xff })
        {
            File.WriteAllText(path, repo.TipId + "\n");
            Assert.Equal(repo.TipId, reader.FindReference(name)!.Id.ToString());
            File.WriteAllBytes(path, [.. System.Text.Encoding.UTF8.GetBytes(repo.TipId), invalid]);
            Assert.Throws<InvalidDataException>(() => reader.FindReference(name));
        }

        foreach (string target in new[] { "début", new string('a', 130) })
        {
            File.WriteAllText(Path.Combine(heads, target), repo.FirstCommitId + "\n");
            File.WriteAllText(path, $"ref: refs/heads/{target}\n");
            Assert.Equal(repo.FirstCommitId, reader.FindReference(name)!.Id.ToString());
            Assert.Equal("refs/heads/" + target, reader.FindReference(name)!.SymbolicTarget);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RepeatedNamesRecheckOverridesAndAmbiguityAcrossReaders(bool sha256)
    {
        using var repo = new ReaderFixture(sha256, true);
        var reader = Repository.Open(repo.DirectoryPath);
        var branch = Path.Combine(repo.DirectoryPath, "refs/heads/main");
        var tag = Path.Combine(repo.DirectoryPath, "refs/tags/main");
        Directory.CreateDirectory(Path.GetDirectoryName(branch)!);
        Directory.CreateDirectory(Path.GetDirectoryName(tag)!);
        var tip = ObjectId.Parse(repo.TipId);
        var other = ObjectId.Parse(repo.FirstCommitId);

        void Verify(ObjectId id)
        {
            Assert.Equal(id, reader.ResolveCommit("main"));
            Assert.Equal(id, reader.ResolveCommit("refs/heads/main"));
            Assert.Equal(id, reader.ReadCommitPair("v1", "main").To.Id);
        }

        Verify(tip);
        var stamp = DateTime.UtcNow.AddMinutes(-3);
        foreach (var id in new[] { other, tip, other })
        {
            File.WriteAllText(branch + ".lock", id + "\n");
            File.SetLastWriteTimeUtc(branch + ".lock", stamp);
            File.Move(branch + ".lock", branch, true);
            Verify(id);
            File.WriteAllText(tag, repo.TaggedCommitId + "\n");
            Assert.Throws<AmbiguousRevisionException>(() => reader.ResolveCommit("main"));
            File.Delete(tag);
            Verify(id);
        }

        Parallel.For(0, 128, i =>
        {
            if (i % 4 == 0) Assert.Null(reader.FindReference("absent" + i));
            Verify(other);
        });
        File.Delete(branch);
        Verify(tip);
        if (OperatingSystem.IsWindows()) return;
        File.CreateSymbolicLink(branch, branch + "-missing");
        Assert.Throws<NotSupportedException>(() => reader.ResolveCommit("main"));
        Assert.Throws<NotSupportedException>(() => reader.ResolveCommit("refs/heads/main"));
        File.WriteAllText(branch + "-missing", repo.FirstCommitId + "\n");
        Assert.Throws<NotSupportedException>(() => reader.FindReference("main"));
        var strict = Repository.Open(repo.DirectoryPath, new RepositoryOptions { FullVerification = true });
        Assert.Throws<NotSupportedException>(() => strict.FindReference("refs/heads/main"));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(100000)]
    [InlineData(131072)]
    public void PackedTableBudgetAccountsForLongerSha256Ids(int entries)
    {
        const int allowance = 8 * 1024 * 1024;
        int extended = allowance + 24 * entries;
        Assert.True(RefStore.CacheableTable(GitObjectFormat.Sha1, allowance, entries));
        Assert.False(RefStore.CacheableTable(GitObjectFormat.Sha1, allowance + 1, entries));
        Assert.True(RefStore.CacheableTable(GitObjectFormat.Sha256, extended, entries));
        Assert.False(RefStore.CacheableTable(GitObjectFormat.Sha256, extended + 1, entries));
        Assert.False(RefStore.CacheableTable(GitObjectFormat.Sha256, extended, 131073));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(127)]
    [InlineData(128)]
    [InlineData(192)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(65535)]
    [InlineData(65536)]
    [InlineData(170000)]
    [InlineData(262143)]
    [InlineData(262144)]
    [InlineData(524288)]
    [InlineData(524300)]
    public void MetadataComparisonChecksEveryChunkWithoutChangingPriorBytes(int changedAt)
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        string path = Path.Combine(repo.DirectoryPath, "packed-refs");
        var data = new byte[524301];
        new Random(178).NextBytes(data);
        File.WriteAllBytes(path, data);
        byte[] Read(byte[]? previous) => MetadataFile.ReadSnapshot(path, data.Length, previous, default)!;
        var first = Read(null);
        Assert.Same(first, Read(first));
        data[changedAt] ^= 1;
        File.WriteAllBytes(path, data);
        var updated = Read(first);
        Assert.NotSame(first, updated);
        Assert.NotEqual(first[changedAt], updated[changedAt]);
        Assert.Equal(data, updated);
        Assert.Same(updated, Read(updated));
        Assert.Throws<InvalidDataException>(() => MetadataFile.ReadSnapshot(path, data.Length - 1, updated, default));
        Assert.Throws<OperationCanceledException>(() => MetadataFile.ReadSnapshot(path, data.Length, updated, new CancellationToken(true)));
    }

    [Fact]
    public void SameSizeNonIdEditsStillRequireACompleteParse()
    {
        using var fixture = new ReaderFixture(false, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var repo = Repository.Open(fixture.DirectoryPath);
        string Line(string id, string name) => $"{id} refs/heads/{name}\n";
        File.WriteAllText(path, Line(fixture.TipId, "a") + Line(fixture.TaggedCommitId, "b"));
        Assert.NotNull(repo.FindReference("b"));
        File.WriteAllText(path, Line(fixture.FirstCommitId, "a") + Line(fixture.TipId, "a"));
        Assert.Throws<InvalidDataException>(() => repo.FindReference("b"));
        File.WriteAllText(path, Line(fixture.FirstCommitId, "a") + Line(fixture.TipId, "c"));
        Assert.Null(repo.FindReference("b"));
        Assert.Equal(fixture.TipId, repo.FindReference("c")!.Id.ToString());
        File.WriteAllText(path, Line(new string('#', 40), "a") + Line(fixture.TipId, "c"));
        Assert.Null(repo.FindReference("a"));
        File.WriteAllText(path, Line(new string('0', 40), "a") + Line(fixture.TipId, "c"));
        Assert.Throws<InvalidDataException>(() => repo.FindReference("c"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UpdatedIdsPreservePeeledEntriesAndActiveEnumerations(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        void Write(string id, string peeled) => File.WriteAllText(path,
            $"# table\r\n\r\n{id} refs/heads/a\r\n{fixture.TagId} refs/tags/v1\r\n^{peeled}\r\n{id} refs/tags/été");
        Write(fixture.TipId, fixture.TaggedCommitId);
        var repo = Repository.Open(fixture.DirectoryPath);
        using var previous = repo.EnumerateReferences().GetEnumerator();
        Assert.True(previous.MoveNext());
        Write(fixture.FirstCommitId, fixture.TaggedCommitId);
        var current = repo.EnumerateReferences().ToArray();
        Assert.Equal(fixture.FirstCommitId, current[0].Id.ToString());
        Assert.Equal(fixture.FirstCommitId, current[2].Id.ToString());
        Assert.Equal(fixture.TaggedCommitId, current[1].PeeledId.ToString());
        Assert.True(previous.MoveNext());
        Assert.True(previous.MoveNext());
        Assert.Equal(fixture.TipId, previous.Current.Id.ToString());
        Write(fixture.TipId, fixture.FirstCommitId);
        Assert.Equal(fixture.FirstCommitId, repo.FindReference("v1")!.PeeledId.ToString());
    }

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    public void QualifiedLookupsRecheckPackedRecordsAndPeeledIds(bool sha256, string newline)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var time = File.GetLastWriteTimeUtc(path);
        string branch = "refs/heads/feature100", tag = "refs/tags/été";
        void Write(string id, string peeled, bool corrupt = false)
        {
            using (var file = File.CreateText(path + ".lock"))
            {
                file.NewLine = newline;
                file.WriteLine("# pack-refs with: peeled sorted ");
                for (int i = 0; i < 200; i++)
                {
                    var value = i == 100 ? id : fixture.TipId;
                    if (corrupt && i == 3) value = new string('0', value.Length);
                    file.WriteLine($"{value} refs/heads/feature{i:D3}");
                }
                file.WriteLine($"{fixture.TagId} {tag}");
                file.WriteLine($"^{peeled}");
            }
            File.SetLastWriteTimeUtc(path + ".lock", time);
            File.Move(path + ".lock", path, true);
        }

        Write(fixture.TipId, fixture.TaggedCommitId);
        var repo = Repository.Open(fixture.DirectoryPath);
        var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        foreach (var reader in new[] { repo, full })
        {
            Assert.Equal(fixture.TipId, reader.FindReference(branch)!.Id.ToString());
            Assert.Equal(fixture.TaggedCommitId, reader.FindReference(tag)!.PeeledId.ToString());
        }
        Write(fixture.FirstCommitId, fixture.FirstCommitId);
        foreach (var reader in new[] { repo, full })
        {
            Assert.Equal(fixture.FirstCommitId, reader.FindReference(tag)!.PeeledId.ToString());
            Assert.Equal(fixture.FirstCommitId, reader.Resolve(branch).ToString());
        }

        // A qualified lookup only needs its own row. Full verification
        // and enumeration detect damage elsewhere in the table.
        Write(fixture.FirstCommitId, fixture.FirstCommitId, corrupt: true);
        Assert.Equal(fixture.FirstCommitId, repo.Resolve(branch).ToString());
        Assert.Equal(fixture.FirstCommitId, repo.FindReference(tag)!.PeeledId.ToString());
        Assert.Throws<InvalidDataException>(() => full.Resolve(branch));
        Assert.Throws<InvalidDataException>(() => repo.EnumerateReferences().ToArray());
        File.Delete(path);
        Assert.Null(repo.FindReference(branch));
    }

    [Fact]
    public async Task PackedSnapshotsRemainConsistentDuringAtomicReplacement()
    {
        using var fixture = new ReaderFixture(false, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var time = File.GetLastWriteTimeUtc(path);
        // Put the two IDs in different read buffers.
        var padding = "#" + new string('x', 270000) + "\n";
        void Publish(string id)
        {
            using var file = new GitLockFile(path);
            file.Content.Write(System.Text.Encoding.UTF8.GetBytes($"{id} refs/heads/a\n{padding}{id} refs/heads/b\n"));
            file.Prepare(durable: false);
            File.SetLastWriteTimeUtc(file.Path, time);
            file.Commit(overwrite: true);
        }
        Publish(fixture.TipId);
        var reader = Repository.Open(fixture.DirectoryPath);
        var worker = Task.Run(() =>
        {
            for (int i = 0; i < 50; i++)
                Publish(i % 2 == 0 ? fixture.TipId : fixture.FirstCommitId);
        });
        try
        {
            for (int i = 0; i < 100; i++)
            {
                var pair = reader.ReadCommitPair("a", "b");
                Assert.Equal(pair.From.Id, pair.To.Id);
            }
        }
        finally { await worker; }
        Assert.Equal(fixture.FirstCommitId, reader.ResolveCommit("b").ToString());
        Publish(new string('0', 40));
        Assert.Throws<InvalidDataException>(() => reader.ResolveCommit("b"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CommitPairsResolveEachEndpointIncludingSymbolsAndSuffixes(bool sha256)
    {
        using var repo = new ReaderFixture(sha256, packed: false);
        var reader = Repository.Open(repo.DirectoryPath);
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs/tags/alias"), "ref: refs/tags/v1\n");
        Check();
        repo.Repack();
        Check();

        File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs/heads/main"), repo.FirstCommitId);
        Assert.Equal(repo.FirstCommitId, reader.ReadCommitPair("v1", "main").To.Id.ToString());
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs/heads/v1"), repo.FirstCommitId);
        Assert.Throws<AmbiguousRevisionException>(() => reader.ReadCommitPair("main", "v1"));
        Assert.Throws<AmbiguousRevisionException>(() => reader.ReadCommitPair("v1", "main"));
        Assert.Throws<ArgumentException>(() => reader.ReadCommitPair("main", "../config"));
        Assert.Throws<KeyNotFoundException>(() => reader.ReadCommitPair("absent", "HEAD"));
        Assert.Throws<InvalidOperationException>(() => reader.ReadCommitPair("HEAD", repo.BlobId));
        Assert.Throws<OperationCanceledException>(() => reader.ReadCommitPair("main", "HEAD", new CancellationToken(true)));

        void Check()
        {
            foreach (var (left, right) in new[] { ("v1", "main"), ("alias", "HEAD"), ("@", "main^"),
                         ("main^", "main~2"), ("v1^{commit}", "refs/heads/main"), (repo.TagId[..8], repo.TipId) })
            {
                var (from, to) = reader.ReadCommitPair(left, right);
                Assert.Equal(reader.ResolveCommit(left), from.Id);
                Assert.Equal(reader.ResolveCommit(right), to.Id);
            }
        }
    }

    [Fact]
    public void MissingLooseNamespacesDoNotHidePackedRefsOrNewDirectories()
    {
        using var repo = new ReaderFixture(false, packed: true);
        var reader = Repository.Open(repo.DirectoryPath);
        var tags = Path.Combine(repo.DirectoryPath, "refs/tags");
        Directory.Delete(tags);
        Directory.Delete(Path.Combine(repo.DirectoryPath, "refs/heads"));
        Assert.Equal(repo.TaggedCommitId, reader.ReadCommitPair("v1", "main").From.Id.ToString());
        Directory.CreateDirectory(tags);
        File.WriteAllText(Path.Combine(tags, "v1"), repo.FirstCommitId);
        Assert.Equal(repo.FirstCommitId, reader.ReadCommitPair("v1", "main").From.Id.ToString());
    }

    [Fact]
    public void ReplacementsAndRemovalOfPackedRefsAreVisibleBetweenPairs()
    {
        using var repo = new ReaderFixture(false, packed: true);
        var reader = Repository.Open(repo.DirectoryPath);
        var path = Path.Combine(repo.DirectoryPath, "packed-refs");
        var timestamp = File.GetLastWriteTimeUtc(path);
        var previous = File.ReadAllText(path);
        Assert.Equal(repo.TipId, reader.ReadCommitPair("v1", "main").To.Id.ToString());
        File.WriteAllText(path, previous.Replace(repo.TipId, repo.FirstCommitId, StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path, timestamp);
        Assert.Equal(repo.FirstCommitId, reader.ReadCommitPair("v1", "main").To.Id.ToString());
        File.Delete(path);
        Assert.Throws<KeyNotFoundException>(() => reader.ReadCommitPair("v1", "main"));
        File.WriteAllText(path, previous);
        Assert.Equal(repo.TipId, reader.ReadCommitPair("v1", "main").To.Id.ToString());
    }

    [Theory]
    [InlineData("refs")]
    [InlineData("refs/heads")]
    [InlineData("packed-refs")]
    public void CommitPairsRespectTheVerificationModeAfterAWarmRead(string name)
    {
        if (OperatingSystem.IsWindows()) return;
        using var repo = new ReaderFixture(false, packed: true);
        var reader = Repository.Open(repo.DirectoryPath);
        var strict = Repository.Open(repo.DirectoryPath, new RepositoryOptions { FullVerification = true });
        var tip = ObjectId.Parse(repo.TipId);
        Assert.Equal(tip, reader.ReadCommitPair("v1", "main").To.Id);
        Assert.Equal(tip, strict.ReadCommitPair("v1", "main").To.Id);
        var path = Path.Combine(repo.DirectoryPath, name);
        if (Directory.Exists(path))
        {
            Directory.Move(path, path + "-old");
            Directory.CreateSymbolicLink(path, path + "-old");
            File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs/heads/main"), repo.FirstCommitId + "\n");
            var first = ObjectId.Parse(repo.FirstCommitId);
            Assert.Equal(first, reader.ReadCommitPair("v1", "main").To.Id);
            Assert.Equal(first, reader.ResolveCommit("HEAD"));
            Assert.Throws<NotSupportedException>(() => strict.ResolveCommit("HEAD"));
        }
        else
        {
            File.Move(path, path + "-old");
            File.CreateSymbolicLink(path, path + "-old");
            Assert.Throws<NotSupportedException>(() => reader.ReadCommitPair("v1", "main"));
        }
        Assert.Throws<NotSupportedException>(() => strict.ReadCommitPair("v1", "main"));
    }

    [Fact]
    public void FullNamesRecheckNestedDirectoriesAfterAMiss()
    {
        using var repo = new ReaderFixture(false, packed: true);
        var reader = Repository.Open(repo.DirectoryPath);
        const string name = "refs/heads/team/build/main";
        Assert.Null(reader.FindReference(name));
        string directory = Path.Combine(repo.DirectoryPath, "refs", "heads", "team");
        Directory.CreateDirectory(Path.Combine(directory, "build"));
        File.WriteAllText(Path.Combine(directory, "build", "main"), repo.TipId + "\n");
        Assert.Equal(repo.TipId, reader.ResolveCommit(name).ToString());
        if (OperatingSystem.IsWindows()) return;
        Directory.Move(directory, directory + "-old");
        Directory.CreateSymbolicLink(directory, directory + "-old");
        Assert.Equal(repo.TipId, reader.ResolveCommit(name).ToString());
        Directory.Delete(directory + "-old", recursive: true);
        Assert.Null(reader.FindReference(name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepackBetweenYieldsDoesNotHideRefs(bool sha256)
    {
        using var repo = new ReaderFixture(sha256, false);
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs", "tags", "z-alias"), "ref: refs/tags/v1\n");
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        using var iterator = refs.Enumerate().GetEnumerator();
        Assert.True(iterator.MoveNext());
        Assert.Equal("refs/heads/main", iterator.Current.Name);
        repo.Repack();
        var tail = new List<GitReference>();
        while (iterator.MoveNext())
            tail.Add(iterator.Current);
        Assert.Equal(["refs/tags/light", "refs/tags/v1", "refs/tags/z-alias"], tail.Select(r => r.Name));
        Assert.Equal(ObjectId.Parse(repo.TagId), tail[^1].Id);
        Assert.Null(tail[^1].PeeledId);
        Assert.Equal(ObjectId.Parse(repo.TaggedCommitId), refs.Resolve("z-alias")?.PeeledId);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsUnbornAndDetachedHead(bool sha256)
    {
        using var repo = new ReaderFixture(sha256, false, empty: true);
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        Assert.Equal(new GitReference("HEAD", null, "refs/heads/main"), refs.Resolve("HEAD"));
        Assert.Null(refs.Resolve("main"));
        Assert.Empty(refs.Enumerate());
        var id = new string('a', sha256 ? 64 : 40);
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "HEAD"), id + "\r\n");
        Assert.Equal(new GitReference("HEAD", ObjectId.Parse(id)), refs.Resolve("@"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RepackAndSubsequentLooseUpdatesAreVisibleToAnOpenReader(bool sha256)
    {
        using var repo = new ReaderFixture(sha256, false);
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        var head = new GitReference("HEAD", ObjectId.Parse(repo.TipId), "refs/heads/main");
        Assert.Equal(head, refs.Resolve("HEAD"));
        Assert.Null(refs.Resolve("v1")!.PeeledId);

        repo.Repack();
        Assert.Equal(head, refs.Resolve("HEAD"));
        var packed = new GitReference("refs/tags/v1", ObjectId.Parse(repo.TagId), null, ObjectId.Parse(repo.TaggedCommitId));
        Assert.Equal(packed, refs.Resolve("tags/v1"));
        Assert.Equal(packed, refs.Resolve("v1"));

        File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs", "tags", "v1"), repo.FirstCommitId + "\n");
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs", "heads", "main.lock"), "unfinished");
        var moved = new GitReference("refs/tags/v1", ObjectId.Parse(repo.FirstCommitId));
        Assert.Equal(moved, refs.Resolve("refs/tags/v1"));
        var all = refs.Enumerate().ToArray();
        Assert.Equal(["refs/heads/main", "refs/tags/light", "refs/tags/v1"], all.Select(r => r.Name));
        Assert.Equal(moved, all[^1]);
    }

    [Fact]
    public void PackedTableChangesEvenWhenLengthAndTimestampAreRestored()
    {
        using var repo = new ReaderFixture(false, true);
        var reader = Repository.Open(repo.DirectoryPath);
        Assert.Equal(repo.TipId, reader.FindReference("main")!.Id.ToString());
        string path = Path.Combine(repo.DirectoryPath, "packed-refs");
        var timestamp = File.GetLastWriteTimeUtc(path);
        string previous = File.ReadAllText(path);
        File.WriteAllText(path, previous.Replace(repo.TipId, repo.FirstCommitId, StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path, timestamp);
        Assert.Equal(repo.FirstCommitId, reader.FindReference("main")!.Id.ToString());
        File.WriteAllText(path, previous.Replace(repo.TipId, new string('0', 40), StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path, timestamp);
        Assert.Throws<InvalidDataException>(() => reader.FindReference("main"));
    }

    [Fact]
    public void ResolvesRemoteSymbolicTargetsAndDetectsCycles()
    {
        using var repo = new ReaderFixture(false, true);
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        Assert.Null(refs.Resolve("origin"));
        var remote = Directory.CreateDirectory(Path.Combine(repo.DirectoryPath, "refs", "remotes", "origin")).FullName;
        File.WriteAllText(Path.Combine(remote, "HEAD"), "ref: refs/remotes/origin/main\n");
        File.WriteAllText(Path.Combine(remote, "main"), "ref: refs/heads/main\n");
        Assert.Equal(new GitReference("refs/remotes/origin/HEAD", ObjectId.Parse(repo.TipId),
            "refs/remotes/origin/main"), refs.Resolve("origin"));
        Assert.Equal(ObjectId.Parse(repo.TipId), refs.Resolve("origin/main")?.Id);
        File.WriteAllText(Path.Combine(remote, "main"), "ref: refs/remotes/origin/HEAD\n");
        Assert.Throws<InvalidDataException>(() => refs.Resolve("origin"));

        var remotes = Path.GetDirectoryName(remote)!;
        Directory.Move(remotes, remotes + "-old");
        Assert.Null(refs.Resolve("origin"));
        if (OperatingSystem.IsWindows()) return;
        Directory.CreateSymbolicLink(remotes, remotes + "-old");
        Assert.Throws<InvalidDataException>(() => refs.Resolve("origin"));
    }

    [Fact]
    public void RequiresQualificationWhenBranchAndTagShareAName()
    {
        using var repo = new ReaderFixture(false, true);
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "refs", "heads", "v1"), repo.FirstCommitId + "\n");
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        Assert.Throws<AmbiguousRevisionException>(() => refs.Resolve("v1"));
        Assert.Equal(ObjectId.Parse(repo.FirstCommitId), refs.Resolve("heads/v1")?.Id);
        Assert.Equal(ObjectId.Parse(repo.TagId), refs.Resolve("refs/tags/v1")?.Id);
    }

    [Fact]
    public void ShallowBoundaryIsReadFromCurrentFile()
    {
        using var repo = new ReaderFixture(true, false);
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        var id = ObjectId.Parse(repo.TaggedCommitId);
        var path = Path.Combine(repo.DirectoryPath, "shallow");
        Assert.False(refs.IsShallow(id));
        File.WriteAllText(path, repo.TaggedCommitId + "\n");
        Assert.True(refs.IsShallow(id));
        Assert.False(refs.IsShallow(ObjectId.Parse(repo.TipId)));
        File.WriteAllText(path, new string('1', 40) + "\n");
        Assert.Throws<InvalidDataException>(() => refs.IsShallow(id));
    }

    [Theory]
    [InlineData("../config")]
    [InlineData("refs/../HEAD")]
    [InlineData("refs//heads/main")]
    [InlineData("refs/heads/../bad")]
    [InlineData("refs/heads/.hidden")]
    [InlineData("refs/heads/main.lock")]
    [InlineData("C:\\bad")]
    [InlineData("/tmp")]
    [InlineData("refs/heads/topic@{1}")]
    public void InvalidNamesCannotRedirectLookups(string name)
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        Assert.Throws<ArgumentException>(() => refs.Resolve(name));
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "HEAD"), "ref: " + name + "\n");
        Assert.Throws<InvalidDataException>(() => refs.Resolve("HEAD"));
    }

    [Theory]
    [InlineData("^{0}")]
    [InlineData("{0} refs/tags/v1\n^{0}\n^{0}")]
    [InlineData("{0} refs/heads/main\n{0} refs/heads/main")]
    [InlineData("0 refs/tags/v1")]
    [InlineData("{0} ../bad")]
    [InlineData("0000000000000000000000000000000000000000 refs/heads/main")]
    public void CorruptPackedReferencesAreReported(string data)
    {
        using var repo = new ReaderFixture(false, false, empty: true);
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        File.WriteAllText(Path.Combine(repo.DirectoryPath, "packed-refs"), data.Replace("{0}", new string('1', 40)));
        Assert.Throws<InvalidDataException>(() => refs.Enumerate().ToArray());
    }

    [Fact]
    public void EnumerationRejectsDirectoryLinksEvenWhenPointLookupsFollowThem()
    {
        if (OperatingSystem.IsWindows())
            return; // Windows symlink creation may require elevated privileges.
        using var repo = new ReaderFixture(false, false);
        Directory.CreateSymbolicLink(Path.Combine(repo.DirectoryPath, "refs", "heads", "link"), ".");
        var refs = new RefStore(RepositoryLayout.Open(repo.DirectoryPath));
        Assert.Equal(ObjectId.Parse(repo.TipId), refs.Resolve("link/main")?.Id);
        Assert.Throws<NotSupportedException>(() => refs.Enumerate().ToArray());
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DiscoveryAndRefsMatchGitInDetachedLinkedWorktree(bool sha256)
    {
        using var repo = new ReaderFixture(sha256, false);
        await GitCli.RunAsync(repo.DirectoryPath, "pack-refs", "--all");
        var path = Path.Combine(repo.DirectoryPath, "checkout");
        await GitCli.RunAsync(repo.DirectoryPath, "worktree", "add", "--detach", path, "v1");
        var layout = RepositoryLayout.Open(path);
        var refs = new RefStore(layout);
        Assert.False(layout.IsBare);
        Assert.Equal(repo.DirectoryPath, layout.CommonDirectory);
        Assert.Equal(path, layout.WorkingDirectory);
        Assert.Equal(new GitReference("HEAD", ObjectId.Parse(repo.TaggedCommitId)), refs.Resolve("HEAD"));
        var expected = await GitCli.RunAsync(path, "show-ref", "--dereference");
        var actual = string.Concat(refs.Enumerate().Select(r => $"{r.Id} {r.Name}\n" +
            (r.PeeledId is { } peeled ? $"{peeled} {r.Name}^{{}}\n" : "")));
        Assert.Equal(expected, System.Text.Encoding.UTF8.GetBytes(actual));
    }

    [Fact]
    public void LooseRefDisappearanceIsDistinctFromAnUnreadableReplacement()
    {
        using var repo = new ReaderFixture(false, false);
        var file = new FileInfo(Path.Combine(repo.DirectoryPath, "refs/tags/v1"));
        Assert.Equal(repo.TagId, MetadataFile.ReadLoose(file, null));
        File.Delete(file.FullName);
        Assert.Null(MetadataFile.ReadLoose(file, repo.TagId));
        Directory.CreateDirectory(file.FullName);
        Assert.Throws<UnauthorizedAccessException>(() => MetadataFile.ReadLoose(file, repo.TagId));
    }
}
