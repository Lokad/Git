using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class PackedLookupTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AQualifiedHitDoesNotDependOnTheSortHeaderButAMissDoes(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string id = fixture.TipId;
        string table = "# pack-refs with: sorted \n" + $"{id} refs/heads/main\n" +
            string.Concat(Enumerable.Range(0, 128).Select(i => $"{id} refs/remotes/f{i:D3}\n"));
        File.WriteAllText(path, table);
        var repo = Repository.Open(fixture.DirectoryPath);
        var strict = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });

        // Keep all offsets unchanged. The direct hit remains conclusive,
        // but a binary search can no longer establish absence.
        File.WriteAllText(path, table.Replace("sorted", "      ").Replace(
            $"{id} refs/remotes/f050", $"{new string('0', id.Length)} refs/remotes/f050"));
        Assert.Equal(id, repo.FindReference("refs/heads/main")!.Id.ToString());
        Assert.Throws<InvalidDataException>(() => repo.FindReference("refs/tags/absent"));
        Assert.Throws<InvalidDataException>(() => repo.FindReference("main"));
        Assert.Throws<InvalidDataException>(() => strict.FindReference("refs/heads/main"));
    }

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    public void FreshLookupsAndEnumerationAgreeOnLargeSortedTables(bool sha256, string newline)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var records = new List<string> { "# pack-refs with: peeled sorted ", $"{fixture.TipId} refs/heads/main" };
        for (int i = 0; i < 128; i++)
            records.Add($"{(i % 2 == 0 ? fixture.FirstCommitId : fixture.TipId)} refs/remotes/origin/f{i:D3}");
        records.Add($"{fixture.TagId} refs/tags/v1.0");
        records.Add($"^{fixture.TaggedCommitId}");
        records.Add($"{fixture.TagId} refs/tags/été");
        records.Add($"^{fixture.TaggedCommitId}");
        records.Add($"{fixture.TipId} refs/tags/\ufffd");
        File.WriteAllText(path, string.Join(newline, records) + newline);

        var repo = Repository.Open(fixture.DirectoryPath);
        var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        var expected = full.EnumerateReferences().ToArray();
        foreach (var reference in expected.Reverse())
            Assert.Equal(reference, repo.FindReference(reference.Name));
        Assert.Null(repo.FindReference("origin/f128"));
        Assert.Equal(fixture.TaggedCommitId, repo.FindReference("été")!.PeeledId.ToString());
        Assert.Equal(expected, repo.EnumerateReferences().ToArray());
    }

    [Fact]
    public void SimplePackedSuffixChecksEveryByteAgainstTheAsciiSubset()
    {
        byte[] suffix = "Z9_abC-0"u8.ToArray();
        for (int i = 0; i < suffix.Length; i++)
        {
            byte original = suffix[i];
            for (int value = 0; value <= byte.MaxValue; value++)
            {
                suffix[i] = (byte)value;
                bool expected = char.IsAsciiLetterOrDigit((char)value) || value is '-' or '_';
                Assert.Equal(expected, RefStore.IsSimplePackedSuffix(suffix));
            }
            suffix[i] = original;
        }
        Assert.False(RefStore.IsSimplePackedSuffix("abcdefg"u8));
        Assert.False(RefStore.IsSimplePackedSuffix("abcdefghi"u8));
    }

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    public void PackedNamesWithSharedPrefixesAgreeWithFullVerification(bool sha256, string newline)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var records = new List<string> { "# pack-refs with: peeled sorted " };
        records.AddRange(Enumerable.Range(0, 128).Select(i => $"{fixture.TipId} refs/heads/f{i:D3}"));
        // The first and last bytes of these tails give opposite orderings.
        // Include a peeled record, a separator and names outside the ASCII subset.
        string[] names = ["0000000Z", "10000000", "10000001", "AZ09_-az", "aaa/bbbb", "bbb-bb_b", "v1.0", "été"];
        foreach (bool ordered in new[] { true, false })
        {
            var lines = new List<string>(records);
            foreach (string tail in ordered ? names : names.Reverse())
            {
                string id = tail == "10000000" ? fixture.TagId : fixture.FirstCommitId;
                lines.Add($"{id} refs/remotes/{tail}");
                if (id == fixture.TagId) lines.Add("^" + fixture.TaggedCommitId);
            }
            File.WriteAllText(path, string.Join(newline, lines) + newline);
            var repo = Repository.Open(fixture.DirectoryPath);
            var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
            foreach (var tail in names)
            {
                string name = "refs/remotes/" + tail;
                Assert.Equal(full.FindReference(name), repo.FindReference(name));
            }
            Assert.Null(repo.FindReference("refs/remotes/10000002"));
            Assert.Equal(full.EnumerateReferences(), repo.EnumerateReferences());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnevenPackedNamesCheckComponentsAcrossTheScanBoundary(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        foreach (var prefix in new[] { "refs/tags/", "refs/heads/", "refs/remotes/" })
        {
            string[] names = Enumerable.Range(1, 96).Select(i => prefix + new string('b', i)).ToArray();
            string tail = string.Join('\n', names.Select(name => $"{fixture.TipId} {name}"));
            void Write(string first) => File.WriteAllText(path,
                $"# pack-refs with: sorted \n{fixture.FirstCommitId} {prefix}{first}\n{tail}\n");

            Write("a/B-0_1");
            var repo = Repository.Open(fixture.DirectoryPath);
            Assert.Equal(names.Prepend(prefix + "a/B-0_1"), repo.EnumerateReferences()
                .Where(r => r.Name.StartsWith(prefix, StringComparison.Ordinal)).Select(r => r.Name));
            foreach (int length in new[] { prefix.Length, 38, 39, 40, 41 })
            {
                string part = new('a', length - prefix.Length);
                foreach (string suffix in new[] { "/", "//a", "?", ".lock", "/.b" })
                {
                    Write(part + suffix);
                    Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
                }
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnevenRunsComparePrefixesAndResumeAfterPeeledRecords(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        const string prefix = "refs/tags/abc";
        string[] names = Enumerable.Range(0, 32).Select(n => prefix + new string('a', n))
            .Concat(Enumerable.Range(0, 80).Select(i => $"{prefix}b/{i:D3}/{new string('x', i % 23 + 1)}"))
            .ToArray();
        string[] records = names.Select((name, i) =>
            $"{(i % 2 == 0 ? fixture.TipId : fixture.FirstCommitId)} {name}").ToArray();
        records[46] = $"{fixture.TagId} {names[46]}\n^{fixture.TaggedCommitId}";
        records[58] += "\r";
        records[67] += ".v1";
        Check();

        // A shorter prefix after its child requires the unsorted parser.
        (records[24], records[25]) = (records[25], records[24]);
        Check();

        void Check()
        {
            File.WriteAllText(Path.Combine(fixture.DirectoryPath, "packed-refs"),
                "# pack-refs with: peeled sorted \n" + string.Join('\n', records) + "\n");
            var repo = Repository.Open(fixture.DirectoryPath);
            var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
            foreach (string name in names.Append(names[67] + ".v1"))
                Assert.Equal(full.FindReference(name), repo.FindReference(name));
            Assert.Equal(ObjectId.Parse(fixture.TaggedCommitId), repo.FindReference(names[46])?.PeeledId);
            Assert.Equal(full.EnumerateReferences(), repo.EnumerateReferences());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReopenedUnevenTablesCheckIdsAndOrderingAcrossTheFirstChangedName(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string[] names = Enumerable.Range(0, 1536)
            .Select(i => $"refs/tags/team/{i:D4}/{new string('x', i % 68 + 1)}").ToArray();
        names[^2] = "refs/tags/version-a";
        names[^1] = "refs/tags/version-b";
        var records = names.Select(name => $"{fixture.TipId} {name}").ToArray();
        records[^2] = $"{fixture.TagId} {names[^2]}\r\n^{fixture.TaggedCommitId}";
        string original = "# pack-refs with: peeled sorted \n" + string.Join('\n', records) + "\n";

        void Write(string text)
        {
            Assert.Equal(original.Length, text.Length);
            File.WriteAllText(path, text);
        }

        Repository Publish()
        {
            Write(original);
            var reader = Repository.Open(fixture.DirectoryPath);
            Assert.Equal(fixture.TaggedCommitId, reader.FindReference(names[^2])!.PeeledId.ToString());
            return reader;
        }

        var changed = original.Replace(fixture.TipId, fixture.FirstCommitId)
            .Replace("^" + fixture.TaggedCommitId, "^" + fixture.TipId);
        // Include record tails just below, at and above 32 and 64 bytes.
        foreach (int i in new[] { 0, 8, 9, 10, 40, 41, 42, 768, names.Length - 1 })
        {
            var prior = Publish();
            string renamed = names[i][..^1] + "z";
            Write(changed.Replace(names[i], renamed));
            var reader = Repository.Open(fixture.DirectoryPath);
            Assert.Null(reader.FindReference(names[i]));
            Assert.Equal(fixture.FirstCommitId, reader.FindReference(renamed)!.Id.ToString());
            Assert.Equal(fixture.TipId, reader.FindReference(names[^2])!.PeeledId.ToString());
            var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
            Assert.Equal(full.EnumerateReferences(), reader.EnumerateReferences());
            GC.KeepAlive(prior);
        }

        var active = Publish();
        string zero = new('0', fixture.TipId.Length);
        foreach (var invalid in new[]
        {
            original.Replace(records[^1], $"{zero} {names[^1]}"),
            original.Replace("^" + fixture.TaggedCommitId, "^" + zero),
            original.Replace(names[^1], names[^2]),
            original.Replace(names[^1], "refs/tags/version-.")
        })
        {
            Write(invalid);
            Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        }
        GC.KeepAlive(active);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void UnevenRunsRejectInvalidRecordsAtOpen(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string id = fixture.TipId;
        const string prefix = "refs/remotes/";
        string[] records = Enumerable.Range(0, 96).Select(i =>
            $"{id} {prefix}{i:D3}/{new string('a', i % 21 + 1)}").ToArray();
        string name = prefix + "034/longer-name";
        foreach (string invalid in new[]
        {
            $"{id[..^1]}g {name}", $"{id}\t{name}", $"{id} {prefix}034//a",
            $"{id} {prefix}034/b/", $"{id} {prefix}034/.a", records[33],
            $"{id} {name}\n^{new string('0', id.Length)}"
        })
        {
            records[34] = invalid;
            File.WriteAllText(Path.Combine(fixture.DirectoryPath, "packed-refs"),
                "# pack-refs with: sorted \n" + string.Join('\n', records) + "\n");
            Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PackedRunsKeepTheLastRecordAndResumeAtTheNextLine(bool sha256, bool varyingIds)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string[] names = new[] { "refs/heads/", "refs/tags/" }
            .SelectMany(root => Enumerable.Range(0, 80).Select(i => $"{root}{i:D8}")).ToArray();
        string[] records = names.Select((name, i) =>
            $"{(varyingIds && i % 2 == 0 ? fixture.FirstCommitId : fixture.TipId)} {name}").ToArray();
        for (int i = 32; i < 36; i++) records[i] = $"{fixture.TaggedCommitId} {names[i]}";
        records[112] = $"{fixture.TagId} {names[112]}\n^{fixture.TaggedCommitId}";

        Check("\n");
        records[48] += "\r";
        records[60] += "\n\n# comment";
        Check("");
        (records[14], records[15]) = (records[15], records[14]);
        Check("\n");

        void Check(string ending)
        {
            File.WriteAllText(path, "# pack-refs with: peeled sorted \n" + string.Join('\n', records) + ending);
            var repo = Repository.Open(fixture.DirectoryPath);
            var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
            foreach (int i in new[] { 0, 14, 15, 31, 32, 35, 36, 48, 60, 79, 80, 111, 112, 113, 159 })
                Assert.Equal(full.FindReference(names[i]), repo.FindReference(names[i]));
            Assert.Equal(ObjectId.Parse(fixture.TaggedCommitId), repo.FindReference(names[112])?.PeeledId);
            Assert.Equal(full.EnumerateReferences(), repo.EnumerateReferences());
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PackedRunsRejectCorruptionInTheMiddleAtOpen(bool sha256, bool varyingIds)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string id = fixture.TipId;
        string[] records = Enumerable.Range(0, 128).Select(i =>
            $"{(varyingIds && i % 2 == 0 ? fixture.FirstCommitId : id)} refs/heads/{i:D8}").ToArray();
        string name = "refs/heads/00000063";
        foreach (var invalid in new[]
        {
            $"{id[..8]}g{id[9..]} {name}", $"{new string('0', id.Length)} {name}",
            $"{id}\t{name}", $"{id} refs/heads/00000062", $"{id} refs/heads/0000006.",
            $"{id} {name}\n^{new string('0', id.Length)}"
        })
        {
            records[63] = invalid;
            Write();
            Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        }

        records[63] = $"{id} refs/replace/{fixture.FirstCommitId}";
        Write();
        Assert.Throws<NotSupportedException>(() => Repository.Open(fixture.DirectoryPath));

        void Write() => File.WriteAllText(path, "# pack-refs with: sorted \n" + string.Join('\n', records) + "\n");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MixedPackedRecordsAgreeWithFullVerificationAcrossLineLengths(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string id = fixture.TipId;
        var prefix = "# pack-refs with: peeled sorted \n" +
            string.Concat(Enumerable.Range(0, 128).Select(i => $"{id} refs/heads/topic-{i:D8}\n"));
        string dotted = $"{id} refs/heads/topic-00000128\n{id} refs/heads/z\r\n" +
            $"{id} refs/remotes/upstream/a.b/c.lock-file\n" +
            $"{fixture.TagId} refs/tags/v1.0\n^{fixture.TaggedCommitId}\r\n" +
            $"{id} refs/tags/v1.1\n";
        string longName = "refs/tags/z." + string.Concat(Enumerable.Repeat(new string('x', 99) + "/", 4));
        foreach (string extra in new[] { "", "\n#" + new string('x', id.Length - 2) + " comment\r\n",
            "\r\n", "# comment\n" })
        {
            File.WriteAllText(path, prefix + extra + dotted + $"{id} refs/tags/été\n");
            Check();
        }
        foreach (int length in new[] { 512, 513 })
        {
            File.WriteAllText(path, prefix + dotted + $"{id} {longName.PadRight(length, 'y')}\n{id} refs/tags/été\n");
            Check();
        }
        File.WriteAllText(path, prefix + dotted.TrimEnd('\n'));
        Check();

        void Check()
        {
            var repo = Repository.Open(fixture.DirectoryPath);
            var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
            foreach (string name in new[] { "refs/heads/topic-00000128", "refs/heads/z",
                "refs/remotes/upstream/a.b/c.lock-file", "refs/tags/v1.0", "refs/tags/v1.1", "refs/tags/été" })
                Assert.Equal(full.FindReference(name), repo.FindReference(name));
            Assert.Equal(full.EnumerateReferences(), repo.EnumerateReferences());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PredictedPackedLengthsCannotHideMalformedDottedComponents(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string id = fixture.TipId;
        string prefix = "# pack-refs with: sorted \n" +
            string.Concat(Enumerable.Range(0, 128).Select(i => $"{id} refs/tags/release-{i:D8}\n"));
        foreach (string tail in new[] { "1000000.", "1.bad//z", "1.x/.bad", "1.lock/z", "100.lock",
            "1.x..bad", "1.x/bad/", "1000\nabc", "1000\0abc" })
        {
            File.WriteAllText(path, prefix + $"{id} refs/tags/release-{tail}\n");
            Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SharedPrefixesCannotHideInvalidOrDuplicatePackedNames(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string prefix = "# pack-refs with: sorted \n" +
            string.Concat(Enumerable.Range(0, 128).Select(i => $"{fixture.TipId} refs/heads/f{i:D3}\n"));
        foreach (string root in new[] { "refs/heads/topic/", "refs/remotes/", "refs/tags/" })
        foreach (string invalid in new[] { "--000000", "/0000000", "0000000/", "00//0000", "000.lock", "aa..bbbb" })
        {
            File.WriteAllText(path, prefix + $"{fixture.TipId} {root}--000000\n{fixture.FirstCommitId} {root}{invalid}\n");
            Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DelayedReadersKeepLargePackedTablesSeparate(bool sha256)
    {
        using var a = new ReaderFixture(sha256, true);
        using var b = new ReaderFixture(sha256, true);
        using var c = new ReaderFixture(sha256, true);
        string[] paths = [a.DirectoryPath, b.DirectoryPath, c.DirectoryPath];
        string[] ids = [a.TipId, b.FirstCommitId, c.TaggedCommitId];
        for (int i = 0; i < paths.Length; i++)
            WriteLargeTable(paths[i], ids[i]);

        var active = Repository.Open(paths[0]);
        Assert.Equal(ids[0], active.FindReference("refs/remotes/topic0001")!.Id.ToString());
        var readers = Enumerable.Range(0, 90).Select(i => Repository.Open(paths[i % 3])).ToArray();
        Parallel.For(0, 3 * readers.Length, i =>
        {
            int index = i % readers.Length;
            int record = i * 31 % 2048;
            string name = $"refs/remotes/topic{record:D4}";
            var other = Repository.Open(paths[(index + 1) % 3]);
            Assert.Equal(ids[(index + 1) % 3], other.FindReference(name)!.Id.ToString());
            Assert.Equal(ids[index % 3], readers[index].FindReference(name)!.Id.ToString());
            Assert.Equal(ids[0], active.FindReference(name)!.Id.ToString());
        });
        for (int i = 0; i < paths.Length; i++)
        {
            var full = Repository.Open(paths[i], new RepositoryOptions { FullVerification = true });
            Assert.Equal(full.EnumerateReferences(), readers[i].EnumerateReferences());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DelayedLookupsSeeEditsAfterSwitchingFromRotationToAPair(bool sha256)
    {
        using var a = new ReaderFixture(sha256, true);
        using var b = new ReaderFixture(sha256, true);
        using var c = new ReaderFixture(sha256, true);
        WriteLargeTable(a.DirectoryPath, a.TipId);
        WriteLargeTable(b.DirectoryPath, b.FirstCommitId);
        WriteLargeTable(c.DirectoryPath, c.TaggedCommitId);

        var readers = new List<(Repository Reader, string Expected)>();
        for (int i = 0; i < 12; i++)
        {
            if (i < 6) readers.Add((Repository.Open(a.DirectoryPath), a.TipId));
            readers.Add((Repository.Open(b.DirectoryPath), b.TaggedCommitId));
            readers.Add((Repository.Open(c.DirectoryPath), c.FirstCommitId));
        }

        string path = Path.Combine(b.DirectoryPath, "packed-refs");
        var stamp = File.GetLastWriteTimeUtc(path);
        WriteLargeTable(b.DirectoryPath, b.TaggedCommitId);
        File.SetLastWriteTimeUtc(path, stamp);
        WriteLargeTable(c.DirectoryPath, c.FirstCommitId);
        File.AppendAllText(Path.Combine(c.DirectoryPath, "packed-refs"), $"{c.TipId} refs/tags/new\n");

        foreach (var (reader, expected) in readers)
            Assert.Equal(expected, reader.FindReference("refs/remotes/topic2047")!.Id.ToString());
        Assert.Equal(c.TipId, readers[^1].Reader.FindReference("refs/tags/new")!.Id.ToString());
        Assert.Null(readers[^2].Reader.FindReference("refs/tags/new"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FirstReadAfterOtherOpensRechecksChangedOrRemovedPackedTables(bool sha256)
    {
        using var a = new ReaderFixture(sha256, true);
        using var b = new ReaderFixture(sha256, true);
        using var c = new ReaderFixture(sha256, true);
        foreach (var fixture in new[] { a, b, c })
            WriteLargeTable(fixture.DirectoryPath, fixture.TipId);
        for (int i = 0; i < 24; i++)
        {
            Repository.Open(a.DirectoryPath);
            Repository.Open(b.DirectoryPath);
            Repository.Open(c.DirectoryPath);
        }
        var first = Repository.Open(a.DirectoryPath);
        var second = Repository.Open(b.DirectoryPath);
        var third = Repository.Open(c.DirectoryPath);
        Repository.Open(a.DirectoryPath);
        Repository.Open(b.DirectoryPath);

        string path = Path.Combine(a.DirectoryPath, "packed-refs");
        var stamp = File.GetLastWriteTimeUtc(path);
        WriteLargeTable(a.DirectoryPath, a.FirstCommitId);
        File.SetLastWriteTimeUtc(path, stamp);
        File.Delete(Path.Combine(b.DirectoryPath, "packed-refs"));
        WriteLargeTable(c.DirectoryPath, new string('0', c.TipId.Length));
        const string name = "refs/remotes/topic1024";
        Assert.Equal(a.FirstCommitId, first.FindReference(name)!.Id.ToString());
        Assert.Null(second.FindReference(name));
        Assert.Throws<InvalidDataException>(() => third.FindReference(name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReopenedReadersRecheckPublishedTablesAfterRotation(bool sha256)
    {
        using var a = new ReaderFixture(sha256, true);
        using var b = new ReaderFixture(sha256, true);
        using var c = new ReaderFixture(sha256, true);
        const string target = "refs/remotes/topic0001";
        string path = Path.Combine(a.DirectoryPath, "packed-refs");
        WriteLargeTable(a.DirectoryPath, a.TipId);
        var original = Repository.Open(a.DirectoryPath);
        Assert.Equal(a.TipId, original.FindReference(target)!.Id.ToString());
        string data = File.ReadAllText(path);
        var stamp = File.GetLastWriteTimeUtc(path);

        void Rotate(string bId, string cId)
        {
            WriteLargeTable(b.DirectoryPath, bId);
            WriteLargeTable(c.DirectoryPath, cId);
            Assert.Equal(bId, Repository.Open(b.DirectoryPath).FindReference(target)!.Id.ToString());
            Assert.Equal(cId, Repository.Open(c.DirectoryPath).FindReference(target)!.Id.ToString());
        }

        void Rewrite(string name, string id)
        {
            string edited = data.Replace($"{a.TipId} {name}\n", $"{id} {name}\n", StringComparison.Ordinal);
            Assert.NotEqual(data, edited);
            Assert.Equal(data.Length, edited.Length);
            File.WriteAllText(path, edited);
            File.SetLastWriteTimeUtc(path, stamp);
        }

        Rotate(b.FirstCommitId, c.TaggedCommitId);
        var delayed = Repository.Open(a.DirectoryPath);
        Rewrite(target, a.FirstCommitId);
        var current = Repository.Open(a.DirectoryPath);
        Assert.Equal(a.FirstCommitId, current.FindReference(target)!.Id.ToString());
        Assert.Equal(a.FirstCommitId, delayed.FindReference(target)!.Id.ToString());
        var full = Repository.Open(a.DirectoryPath, new RepositoryOptions { FullVerification = true });
        Assert.Equal(full.EnumerateReferences(), current.EnumerateReferences());

        Rotate(b.TaggedCommitId, c.TipId);
        data = File.ReadAllText(path);
        Rewrite("refs/remotes/topic2047", new string('0', a.TipId.Length));
        Assert.Throws<InvalidDataException>(() => Repository.Open(a.DirectoryPath));
        GC.KeepAlive(original);
        GC.KeepAlive(current);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConcurrentReadersKeepPublishedBytesSeparateAfterEviction(bool sha256)
    {
        var fixtures = new List<ReaderFixture>();
        try
        {
            var readers = new List<Repository>();
            const string tag = "refs/tags/version";
            for (int i = 0; i < 19; i++)
            {
                var fixture = new ReaderFixture(sha256, true);
                fixtures.Add(fixture);
                string id = i % 2 == 0 ? fixture.TipId : fixture.FirstCommitId;
                string prefix = $"refs/remotes/team{i:D2}/";
                string table = "# pack-refs with: peeled sorted \n" +
                    string.Concat(Enumerable.Range(0, 1536).Select(n => $"{id} {prefix}{n:D4}\n")) +
                    $"{fixture.TagId} {tag}\n^{fixture.TaggedCommitId}\n";
                File.WriteAllText(Path.Combine(fixture.DirectoryPath, "packed-refs"), table);
                var repo = Repository.Open(fixture.DirectoryPath);
                Assert.Equal(id, repo.FindReference(prefix + "0000")!.Id.ToString());
                readers.Add(repo);
            }
            Parallel.For(0, fixtures.Count * 3, n =>
            {
                int i = n % fixtures.Count;
                var fixture = fixtures[i];
                string own = $"refs/remotes/team{i:D2}/1535";
                string other = $"refs/remotes/team{(i + 1) % fixtures.Count:D2}/1535";
                var fresh = Repository.Open(fixture.DirectoryPath);
                foreach (var reader in new[] { readers[i], fresh })
                {
                    Assert.Equal(i % 2 == 0 ? fixture.TipId : fixture.FirstCommitId, reader.FindReference(own)!.Id.ToString());
                    Assert.Null(reader.FindReference(other));
                    Assert.Equal(ObjectId.Parse(fixture.TaggedCommitId), reader.FindReference(tag)!.PeeledId);
                }
            });
        }
        finally
        {
            foreach (var fixture in fixtures) fixture.Dispose();
        }
    }

    private static void WriteLargeTable(string directory, string id)
    {
        string text = "# pack-refs with: sorted \n" +
            string.Concat(Enumerable.Range(0, 2048).Select(i => $"{id} refs/remotes/topic{i:D4}\n"));
        File.WriteAllText(Path.Combine(directory, "packed-refs"), text);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReopeningChecksTheWholePackedTableEvenWithIdenticalFileMetadata(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string prefix = "# pack-refs with: sorted \n" +
            string.Concat(Enumerable.Range(0, 2048).Select(i => $"{fixture.TipId} refs/remotes/origin/f{i:D4}\n"));
        Assert.True(prefix.Length > 128 * 1024);
        var stamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        void Write(string id)
        {
            File.WriteAllText(path, prefix + $"{id} refs/tags/last\n");
            File.SetLastWriteTimeUtc(path, stamp);
        }

        Write(fixture.TipId);
        var first = Repository.Open(fixture.DirectoryPath);
        Assert.Equal(fixture.TipId, first.Resolve("last").ToString());
        var second = Repository.Open(fixture.DirectoryPath);
        Assert.Equal(fixture.TipId, second.Resolve("last").ToString());
        Write(new string('0', fixture.TipId.Length));
        Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        Write(fixture.FirstCommitId);
        var changed = Repository.Open(fixture.DirectoryPath);
        Assert.Equal(fixture.FirstCommitId, changed.Resolve("last").ToString());
        Assert.Equal(fixture.TipId, changed.Resolve("origin/f0000").ToString());
        Assert.Equal(fixture.TipId, changed.Resolve("origin/f2047").ToString());
        GC.KeepAlive(first);
        GC.KeepAlive(second);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReopeningValidatesPackedIdsAgainstTheCurrentObjectFormat(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        using var other = new ReaderFixture(!sha256, true, empty: true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        File.WriteAllText(path, "# pack-refs with: sorted \n" +
            string.Concat(Enumerable.Range(0, 128).Select(i => $"{fixture.TipId} refs/tags/v{i:D3}\n")));
        var first = Repository.Open(fixture.DirectoryPath);
        File.Copy(Path.Combine(other.DirectoryPath, "config"), Path.Combine(fixture.DirectoryPath, "config"), true);
        Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        GC.KeepAlive(first);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FreshPairRechecksDirectIdsAndPeelsBeforeEnumeration(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string rest = string.Concat(Enumerable.Range(0, 128).Select(i => $"{fixture.TipId} refs/remotes/f{i:D3}\n"));
        void Write(string branch, string tag, string peeled) => File.WriteAllText(path,
            $"# pack-refs with: peeled sorted \n{branch} refs/heads/main\n{rest}{tag} refs/tags/v1\n^{peeled}\n");

        Write(fixture.FirstCommitId, fixture.TaggedCommitId, fixture.TaggedCommitId);
        var repo = Repository.Open(fixture.DirectoryPath);
        Write(fixture.TipId, fixture.TagId, fixture.TaggedCommitId);
        var pair = repo.ReadCommitPair("main", "v1");
        Assert.Equal(fixture.TipId, pair.From.Id.ToString());
        Assert.Equal(fixture.TaggedCommitId, pair.To.Id.ToString());
        Assert.Equal(fixture.TagId, repo.FindReference("v1")!.Id.ToString());
        Write(fixture.TipId, fixture.TagId, fixture.FirstCommitId);
        Assert.Equal(fixture.FirstCommitId, repo.FindReference("v1")!.PeeledId.ToString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void OpeningLargeSortedTablesValidatesEvenUnrequestedRecords(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string prefix = "# pack-refs with: peeled sorted \n" +
            string.Concat(Enumerable.Range(0, 128).Select(i => $"{fixture.TipId} refs/heads/f{i:D3}\n"));
        string id = fixture.TipId, zero = new('0', id.Length);
        foreach (string record in new[] { $"{id} refs/heads/f127", $"{id} refs/tags/", $"{id} refs/tags/a//b",
            $"{id} refs/tags/b.lock", $"{id} refs/worktree/hidden", $"{zero} refs/tags/b",
            $"{id} refs/tags/b\n^{zero}", $"{id} refs/tags/b\n^{id}\n^{id}", $"{id} refs/tags/b\0" })
        {
            File.WriteAllText(path, prefix + record + "\n");
            Assert.Throws<InvalidDataException>(() => Repository.Open(fixture.DirectoryPath));
        }
        File.WriteAllText(path, prefix + $"{id} refs/replace/{fixture.FirstCommitId}\n");
        Assert.Throws<NotSupportedException>(() => Repository.Open(fixture.DirectoryPath));
        File.WriteAllText(path, prefix + "#" + new string('x', id.Length - 1) + $" comment\n{id} refs/tags/b\n");
        Assert.Equal(id, Repository.Open(fixture.DirectoryPath).Resolve("b").ToString());
    }

    [Theory]
    [InlineData(false, "\n")]
    [InlineData(true, "\r\n")]
    public void ShortNamesRecheckAdjacentNamesAndPeeledRecordsOnReplacement(bool sha256, string newline)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var timestamp = File.GetLastWriteTimeUtc(path);
        void Publish(string branch, string peeled, bool damage = false)
        {
            using (var file = File.CreateText(path + ".lock"))
            {
                file.NewLine = newline;
                file.WriteLine("# pack-refs with: peeled sorted ");
                file.WriteLine($"{fixture.TipId} refs/heads/main");
                file.WriteLine($"{fixture.FirstCommitId} refs/heads/{branch}");
                for (int i = 0; i < 200; i++)
                {
                    string value = damage && i == 100 ? new string('0', fixture.TipId.Length) : fixture.TipId;
                    file.WriteLine($"{value} refs/remotes/origin/feature{i:D3}");
                }
                file.WriteLine($"{fixture.TagId} refs/tags/v1");
                file.WriteLine($"^{peeled}");
                file.WriteLine($"{fixture.TipId} refs/tags/été");
            }
            File.SetLastWriteTimeUtc(path + ".lock", timestamp);
            File.Move(path + ".lock", path, true);
        }

        Publish("v0", fixture.TaggedCommitId);
        var repo = Repository.Open(fixture.DirectoryPath);
        var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        long size = new FileInfo(path).Length;
        Assert.Equal(fixture.TipId, repo.Resolve("été").ToString());
        Assert.Null(repo.FindReference("before"));
        Assert.Null(repo.FindReference("origin/feature201"));
        Assert.Equal(fixture.TaggedCommitId, repo.FindReference("v1")!.PeeledId.ToString());
        Assert.Equal(fixture.TipId, repo.ReadCommitPair("v1", "main").To.Id.ToString());

        Publish("v1", fixture.TaggedCommitId);
        Assert.Equal(size, new FileInfo(path).Length);
        Assert.Throws<AmbiguousRevisionException>(() => repo.ReadCommitPair("v1", "main"));
        Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference("v1"));
        Assert.Equal(fixture.FirstCommitId, repo.FindReference("refs/heads/v1")!.Id.ToString());
        Publish("v2", fixture.FirstCommitId);
        Assert.Equal(fixture.FirstCommitId, repo.FindReference("v1")!.PeeledId.ToString());
        Assert.Null(repo.FindReference("v0"));

        Publish("v2", fixture.FirstCommitId, damage: true);
        Assert.Equal(fixture.TagId, repo.FindReference("v1")!.Id.ToString());
        Assert.Equal(fixture.TipId, repo.ReadCommitPair("v1", "main").To.Id.ToString());
        Assert.Throws<InvalidDataException>(() => repo.FindReference("origin/feature100"));
        Assert.Throws<InvalidDataException>(() => full.FindReference("v1"));
        Assert.Throws<InvalidDataException>(() => repo.EnumerateReferences().ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANewPackedNameCanFallAtEitherEdgeOrByAPeeledRecord(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        void Publish(string first, string middle, string last)
        {
            using var file = File.CreateText(path);
            file.WriteLine("# pack-refs with: peeled sorted ");
            file.WriteLine($"{fixture.TipId} refs/heads/{first}");
            for (int i = 0; i < 128; i++) file.WriteLine($"{fixture.TipId} refs/remotes/{i:D3}");
            file.WriteLine($"{fixture.TagId} refs/tags/a");
            file.WriteLine($"^{fixture.TaggedCommitId}");
            file.WriteLine($"{fixture.FirstCommitId} refs/tags/{middle}");
            file.WriteLine($"{fixture.TipId} refs/tags/{last}");
        }
        Publish("bbb", "ddd", "yyy");
        var repo = Repository.Open(fixture.DirectoryPath);
        foreach (var name in new[] { "aaa", "ccc", "zzz" }) Assert.Null(repo.FindReference(name));
        Publish("aaa", "ddd", "yyy");
        Assert.Equal(fixture.TipId, repo.Resolve("aaa").ToString());
        Publish("aaa", "ccc", "yyy");
        Assert.Equal(fixture.FirstCommitId, repo.Resolve("ccc").ToString());
        Publish("aaa", "ccc", "zzz");
        Assert.Equal(fixture.TipId, repo.Resolve("zzz").ToString());
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs/tags/aaa"), fixture.TipId + "\n");
        Assert.Throws<AmbiguousRevisionException>(() => repo.Resolve("aaa"));
    }

    [Theory]
    [InlineData("# pack-refs with: sorted\n", true)]
    [InlineData("# pack-refs with: unsorted\n", false)]
    [InlineData("", false)]
    public void ShortNamesRequireSortedHeaderAndOrderedRecords(string header, bool outOfOrder)
    {
        using var fixture = new ReaderFixture(false, true);
        var path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var names = Enumerable.Range(0, 128).Select(i => $"refs/heads/branch{i:D3}").ToArray();
        if (outOfOrder) (names[66], names[67]) = (names[67], names[66]);
        string contents = header + string.Concat(names.Select(n => $"{fixture.TipId} {n}\n"));
        File.WriteAllText(path, contents);
        var repo = Repository.Open(fixture.DirectoryPath);
        Assert.Equal(fixture.TipId, repo.Resolve("branch001").ToString());
        File.WriteAllText(path, contents.Replace($"{fixture.TipId} {names[95]}", $"{new string('0', 40)} {names[95]}"));
        Assert.Throws<InvalidDataException>(() => repo.Resolve("branch001"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShortNamePairsUseOneVersionAcrossDistantRecords(bool reopen)
    {
        using var fixture = new ReaderFixture(false, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string middle = string.Concat(Enumerable.Range(0, 2048).Select(i =>
            $"{fixture.TipId} refs/remotes/origin/feature{i:D4}\n"));
        void Publish(string id)
        {
            File.WriteAllText(path + ".lock",
                $"# pack-refs with: sorted \n{id} refs/heads/alpha\n{middle}{id} refs/tags/beta\n");
            File.Move(path + ".lock", path, true);
        }
        Publish(fixture.FirstCommitId);
        var repo = Repository.Open(fixture.DirectoryPath);
        var changes = Task.Run(() =>
        {
            for (int i = 0; i < 32; i++) Publish(i % 2 == 0 ? fixture.TipId : fixture.FirstCommitId);
        });
        try
        {
            for (int i = 0; i < 128; i++)
            {
                var reader = reopen ? Repository.Open(fixture.DirectoryPath) : repo;
                var (a, b) = reader.ReadCommitPair("alpha", "beta");
                Assert.Equal(a.Id, b.Id);
            }
        }
        finally { await changes; }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void ReadBothChangedIdsWithoutRefreshingUnrelatedRecords(bool sha256, bool sorted)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var time = File.GetLastWriteTimeUtc(path);
        string middle = string.Concat(Enumerable.Range(0, 2048).Select(i =>
            $"{fixture.TipId} refs/remotes/origin/feature{i:D4}\n"));
        string header = sorted ? "# pack-refs with: peeled sorted \n" : "";
        string left = sorted ? "alpha" : "refs/heads/alpha", right = sorted ? "beta" : "refs/tags/beta";
        void Publish(string branch, string tag, string peeled, bool damage)
        {
            var rest = damage ? middle.Replace($"{fixture.TipId} refs/remotes/origin/feature0888",
                $"{new string('0', fixture.TipId.Length)} refs/remotes/origin/feature0888") : middle;
            File.WriteAllText(path + ".lock", $"{header}{branch} refs/heads/alpha\n" +
                $"{rest}{tag} refs/tags/beta\n^{peeled}\n");
            File.SetLastWriteTimeUtc(path + ".lock", time);
            File.Move(path + ".lock", path, true);
        }
        Publish(fixture.FirstCommitId, fixture.TaggedCommitId, fixture.TaggedCommitId, false);
        var repo = Repository.Open(fixture.DirectoryPath);
        var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        long length = new FileInfo(path).Length;
        using var active = repo.EnumerateReferences().GetEnumerator();
        Assert.True(active.MoveNext());
        Publish(fixture.TipId, fixture.TagId, fixture.TaggedCommitId, true);
        Assert.Equal(length, new FileInfo(path).Length);
        var first = repo.ReadCommitPair(left, right);
        Assert.Equal(fixture.TipId, first.From.Id.ToString());
        Assert.Equal(fixture.TaggedCommitId, first.To.Id.ToString());
        var second = repo.ReadCommitPair("refs/tags/beta", "refs/heads/alpha");
        Assert.Equal(first.From.Id, second.To.Id);
        Assert.Equal(first.To.Id, second.From.Id);
        Assert.Equal(fixture.TagId, repo.Resolve(right).ToString());
        Assert.Equal(fixture.TaggedCommitId, repo.FindReference(right)!.PeeledId.ToString());
        Assert.Throws<InvalidDataException>(() => full.ReadCommitPair(left, right));
        Assert.Throws<InvalidDataException>(() => repo.Resolve("origin/feature0888"));
        Assert.Equal(fixture.FirstCommitId, active.Current.Id.ToString());
        Assert.True(active.MoveNext());
        Publish(new string('0', fixture.TipId.Length), fixture.TagId, fixture.TaggedCommitId, false);
        Assert.Throws<InvalidDataException>(() => repo.ReadCommitPair(left, right));
        Publish(fixture.TipId, fixture.TagId, fixture.FirstCommitId, false);
        Assert.Equal(fixture.FirstCommitId, repo.FindReference(right)!.PeeledId.ToString());
        Assert.Equal(fixture.TipId, repo.ResolveCommit(left).ToString());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RepeatedQualifiedLookupsFollowLooseSymbolsAndPrivateTargets(bool sha256, bool full)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = full });
        const string main = "refs/heads/main", local = "refs/bisect/good";
        string branch = Path.Combine(fixture.DirectoryPath, main);
        string target = Path.Combine(fixture.DirectoryPath, local);
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var packed = new GitReference(main, ObjectId.Parse(fixture.TipId));
        Assert.Equal(packed, repo.FindReference(main));
        Assert.Equal(packed, repo.FindReference(main));

        File.WriteAllText(branch, "ref: refs/tags/v1\n");
        Assert.Equal(new GitReference(main, ObjectId.Parse(fixture.TagId), "refs/tags/v1",
            ObjectId.Parse(fixture.TaggedCommitId)), repo.FindReference(main));
        File.WriteAllText(branch, $"ref: {local}\n");
        Assert.Equal(new GitReference(main, null, local), repo.FindReference(main));
        File.WriteAllText(target, fixture.FirstCommitId + "\n");
        Assert.Equal(new GitReference(main, ObjectId.Parse(fixture.FirstCommitId), local), repo.FindReference(main));
        File.WriteAllText(target, $"ref: {main}\n");
        Assert.Throws<InvalidDataException>(() => repo.FindReference(main));

        File.Delete(branch);
        Assert.Equal(packed, repo.FindReference(main));
        File.Delete(target);
        Assert.Null(repo.FindReference(local));
        Assert.Null(repo.FindReference(local));
        File.WriteAllText(target, "ref: refs/heads/main\n");
        Assert.Equal(new GitReference(local, packed.Id, main), repo.FindReference(local));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedFullNamesTrackHitsAndMissesAcrossPackedTableReplacement(bool sha256)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(sha256, true);
        const string oldName = "refs/tags/light", newName = "refs/tags/other";
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string table = File.ReadAllText(path);
        var timestamp = File.GetLastWriteTimeUtc(path);
        var oldReader = Repository.Open(fixture.DirectoryPath);
        var newReader = Repository.Open(fixture.DirectoryPath);
        var id = ObjectId.Parse(fixture.FirstCommitId);

        var original = new GitReference(oldName, id);
        var replacement = new GitReference(newName, id);
        void Check(GitReference? oldRef, GitReference? newRef)
        {
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(oldRef, oldReader.FindReference(oldName));
                Assert.Equal(newRef, newReader.FindReference(newName));
            }
        }

        Check(original, null);
        await Task.Delay(1100);
        Check(original, null);

        string loose = Path.Combine(fixture.DirectoryPath, newName);
        File.WriteAllText(loose, "ref: refs/heads/main\n");
        Assert.Equal(fixture.TipId, newReader.ResolveCommit(newName).ToString());
        File.Delete(loose);
        Check(original, null);

        File.WriteAllText(path + ".lock", table.Replace(oldName, newName, StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path + ".lock", timestamp);
        File.Move(path + ".lock", path, true);
        Check(null, replacement);
        await Task.Delay(1100);
        Check(null, replacement);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task AlternatingTagsTrackAnOverrideMovingBetweenNames(bool sha256, bool qualified)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var verified = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        var light = new GitReference("refs/tags/light", ObjectId.Parse(fixture.FirstCommitId));
        var version = new GitReference("refs/tags/v1", ObjectId.Parse(fixture.TagId),
            PeeledId: ObjectId.Parse(fixture.TaggedCommitId));
        var tip = ObjectId.Parse(fixture.TipId);
        string left = qualified ? light.Name : "light";
        string right = qualified ? version.Name : "v1";
        string path = Path.Combine(fixture.DirectoryPath, light.Name);
        string other = Path.Combine(fixture.DirectoryPath, version.Name);

        void Check(Repository reader, GitReference a, GitReference b)
        {
            Assert.Equal(a, reader.FindReference(left));
            Assert.Equal(b, reader.FindReference(right));
        }

        Check(repo, light, version);
        if (OperatingSystem.IsLinux()) await Task.Delay(1100);
        for (int i = 0; i < 3; i++) Check(repo, light, version);

        File.WriteAllText(path, tip + "\n");
        var loose = new GitReference(light.Name, tip);
        Check(repo, loose, version);
        Check(verified, loose, version);
        File.Move(path, other);
        var moved = new GitReference(version.Name, tip);
        Check(repo, light, moved);
        Check(verified, light, moved);
        Parallel.For(0, 32, _ => Check(repo, light, moved));
        File.Delete(other);
        Check(repo, light, version);
        Check(verified, light, version);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RepeatedShortTagLookupsCheckAllLooseSpellingsAndRestoreThePeel(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var commit = ObjectId.Parse(fixture.TaggedCommitId);
        var tag = new GitReference("refs/tags/v1", ObjectId.Parse(fixture.TagId), PeeledId: commit);
        var first = ObjectId.Parse(fixture.FirstCommitId);
        Assert.Equal(tag, repo.FindReference("v1"));
        if (OperatingSystem.IsLinux()) await Task.Delay(1100);

        foreach (string spelling in new[] { "refs/v1", "refs/heads/v1", "refs/remotes/v1", "refs/remotes/v1/HEAD" })
        {
            string path = Path.Combine(fixture.DirectoryPath, spelling);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            for (int i = 0; i < 3; i++) Assert.Equal(commit, repo.ResolveCommit("v1"));
            File.WriteAllText(path, spelling.EndsWith("/HEAD", StringComparison.Ordinal)
                ? "ref: refs/heads/main\n" : first + "\n");
            Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference("v1"));
            Assert.Throws<AmbiguousRevisionException>(() => repo.ReadCommitPair("light", "v1"));
            File.Delete(path);
            Assert.Equal(tag, repo.FindReference("v1"));
        }

        string loose = Path.Combine(fixture.DirectoryPath, tag.Name);
        File.WriteAllText(loose, first + "\n");
        Assert.Equal(new GitReference(tag.Name, first), repo.FindReference("v1"));
        Assert.Equal(first, repo.ReadCommitPair("v1", "main").From.Id);
        File.Delete(loose);
        Assert.Equal(tag, repo.FindReference("v1"));
        Assert.Equal(commit, repo.ReadCommitPair("main", "v1").To.Id);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettledShortNamesTrackDirectOverridesByValueAndSpelling(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var tip = ObjectId.Parse(fixture.TipId);
        var first = ObjectId.Parse(fixture.FirstCommitId);
        string branch = Path.Combine(fixture.DirectoryPath, "refs/heads/topic");
        string tag = Path.Combine(fixture.DirectoryPath, "refs/tags/topic");
        File.WriteAllText(branch, tip + "\n");
        var timestamp = File.GetLastWriteTimeUtc(branch);
        var topic = new GitReference("refs/heads/topic", tip);
        Assert.Equal(topic, repo.FindReference("topic"));
        if (OperatingSystem.IsLinux()) await Task.Delay(1100);
        for (int i = 0; i < 3; i++) Assert.Equal(topic, repo.FindReference("topic"));

        File.WriteAllText(branch, first + "\n");
        File.SetLastWriteTimeUtc(branch, timestamp);
        Assert.Equal(new GitReference(topic.Name, first), repo.FindReference("topic"));
        File.Move(branch, tag);
        Assert.Equal(new GitReference("refs/tags/topic", first), repo.FindReference("topic"));
        File.WriteAllText(branch, first + "\n");
        Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference("topic"));
        File.Delete(tag);
        for (int i = 0; i < 3; i++) Assert.Equal(first, repo.ResolveCommit("topic"));
        File.WriteAllText(branch, "ref: refs/tags/light\n");
        Assert.Equal(new GitReference(topic.Name, first, "refs/tags/light"), repo.FindReference("topic"));
        File.Delete(branch);
        Assert.Null(repo.FindReference("topic"));

        var main = new GitReference("refs/heads/main", tip);
        string path = Path.Combine(fixture.DirectoryPath, main.Name);
        for (int i = 0; i < 3; i++) Assert.Equal(main, repo.FindReference("main"));
        File.WriteAllText(path, first + "\n");
        for (int i = 0; i < 3; i++) Assert.Equal(first, repo.ResolveCommit("main"));
        File.Delete(path);
        Assert.Equal(main, repo.FindReference("main"));

        File.WriteAllText(branch, first + "\n");
        for (int i = 0; i < 3; i++) Assert.Equal(first, repo.ResolveCommit("topic"));
        string packed = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var table = File.ReadAllText(packed);
        File.WriteAllText(packed + ".lock", table.Replace("refs/tags/light", "refs/tags/topic", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(packed + ".lock", File.GetLastWriteTimeUtc(packed));
        File.Move(packed + ".lock", packed, true);
        Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference("topic"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SettledShortNamesRecheckSymbolsRemoteHeadsAndNewPackedSpellings(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        string table = File.ReadAllText(path).Replace("refs/tags/light", "refs/tags/also", StringComparison.Ordinal);
        File.WriteAllText(path, table);
        var timestamp = File.GetLastWriteTimeUtc(path);
        var repo = Repository.Open(fixture.DirectoryPath);
        var main = new GitReference("refs/heads/main", ObjectId.Parse(fixture.TipId));
        Assert.Equal(main, repo.FindReference("main"));
        if (OperatingSystem.IsLinux()) await Task.Delay(1100);
        for (int i = 0; i < 3; i++) Assert.Equal(main, repo.FindReference("main"));

        string branch = Path.Combine(fixture.DirectoryPath, main.Name);
        File.WriteAllText(branch, "ref: refs/tags/v1\n");
        Assert.Equal(fixture.TaggedCommitId, repo.ResolveCommit("main").ToString());
        File.Delete(branch);
        Assert.Equal(main, repo.FindReference("main"));

        for (int i = 0; i < 3; i++) Assert.Null(repo.FindReference("origin"));
        string remote = Path.Combine(fixture.DirectoryPath, "refs", "remotes", "origin");
        Directory.CreateDirectory(remote);
        File.WriteAllText(Path.Combine(remote, "HEAD"), "ref: refs/heads/main\n");
        Assert.Equal(new GitReference("refs/remotes/origin/HEAD", main.Id, main.Name), repo.FindReference("origin"));

        for (int i = 0; i < 3; i++) Assert.Equal(main, repo.FindReference("main"));
        File.WriteAllText(path + ".lock", table.Replace("refs/tags/also", "refs/tags/main", StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path + ".lock", timestamp);
        File.Move(path + ".lock", path, true);
        Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference("main"));
        Assert.Equal(main, repo.FindReference(main.Name));
    }

    [Theory]
    [InlineData("main", "refs")]
    [InlineData("main", "refs/heads")]
    [InlineData("v1", "refs/tags")]
    [InlineData("refs/heads/main", "refs")]
    [InlineData("refs/tags/v1", "refs/tags")]
    public void RepeatedLookupRejectsAParentReplacedByALink(string name, string parent)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        for (int i = 0; i < 3; i++) Assert.NotNull(repo.FindReference(name));

        string path = Path.Combine(fixture.DirectoryPath, parent);
        Directory.Move(path, path + "-old");
        Directory.CreateSymbolicLink(path, path + "-old");
        Assert.Throws<NotSupportedException>(() => repo.FindReference(name));
    }

    [Theory]
    [InlineData("main")]
    [InlineData("refs/heads/main")]
    public void RepeatedLookupSeesAnOverrideInARecreatedDirectory(string name)
    {
        using var fixture = new ReaderFixture(true, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var packed = new GitReference("refs/heads/main", ObjectId.Parse(fixture.TipId));
        for (int i = 0; i < 3; i++) Assert.Equal(packed, repo.FindReference(name));

        string heads = Path.Combine(fixture.DirectoryPath, "refs", "heads");
        Directory.Delete(heads);
        Assert.Equal(packed, repo.FindReference(name));
        Directory.CreateDirectory(heads);
        File.WriteAllText(Path.Combine(heads, "main"), fixture.FirstCommitId + "\n");
        Assert.Equal(new GitReference(packed.Name, ObjectId.Parse(fixture.FirstCommitId)), repo.FindReference(name));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void NestedPackedLookupsSeeNewAndRemovedLooseOverrides(bool sha256, bool full)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = full });
        var names = new[] { 1, 2, 8, 9, 16, 32, 100 }.Select(depth =>
            $"refs/tags/{string.Concat(Enumerable.Repeat("x/", depth))}v1").Order(StringComparer.Ordinal).ToArray();
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "packed-refs"), "# pack-refs with: sorted \n" +
            string.Concat(names.Select(name => $"{fixture.TipId} {name}\n")));
        var packed = ObjectId.Parse(fixture.TipId);
        var loose = ObjectId.Parse(fixture.FirstCommitId);
        foreach (var name in names.Reverse())
        foreach (var lookup in new[] { name, name["refs/tags/".Length..] })
        {
            string path = Path.Combine(fixture.DirectoryPath, name);
            string parent = Path.GetDirectoryName(path)!;
            for (int i = 0; i < 3; i++) Assert.Equal(packed, repo.FindReference(lookup)?.Id);
            Directory.CreateDirectory(parent);
            Assert.Equal(packed, repo.FindReference(lookup)?.Id);
            File.WriteAllText(path, fixture.FirstCommitId + "\n");
            Assert.Equal(loose, repo.FindReference(lookup)?.Id);
            Directory.Move(parent, parent + "-old");
            Assert.Equal(packed, repo.FindReference(lookup)?.Id);
            Directory.Move(parent + "-old", parent);
            Assert.Equal(loose, repo.FindReference(lookup)?.Id);
            File.Delete(path);
            Assert.Equal(packed, repo.FindReference(lookup)?.Id);
            Directory.Delete(parent, recursive: true);
        }
        Parallel.For(0, 32, i => Assert.Equal(packed, repo.FindReference(names[i % names.Length])?.Id));
        Parallel.For(0, 32, i => Assert.Equal(packed, repo.FindReference(names[i % names.Length]["refs/tags/".Length..])?.Id));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DeepLookupsRecoverWhenTheFirstMissingParentChanges(bool sha256, bool full)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(sha256, true);
        string prefix = new string('s', 113);
        string suffix = prefix + "/" + string.Concat(Enumerable.Repeat("x/", 63)) + "v1";
        string name = "refs/tags/" + suffix;
        string path = Path.Combine(fixture.DirectoryPath, name);
        string first = Path.Combine(fixture.DirectoryPath, "refs/tags", prefix);
        string last = Path.GetDirectoryName(path)!;
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "packed-refs"),
            $"# pack-refs with: sorted \n{fixture.TipId} {name}\n");
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = full });
        var packed = ObjectId.Parse(fixture.TipId);
        var loose = ObjectId.Parse(fixture.FirstCommitId);
        void CheckBoth(ObjectId id)
        {
            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(id, repo.FindReference(name)?.Id);
                Assert.Equal(id, repo.FindReference(suffix)?.Id);
            }
        }

        CheckBoth(packed);
        Directory.CreateDirectory(last);
        File.WriteAllText(path, fixture.FirstCommitId + "\n");
        CheckBoth(loose);
        Directory.Move(last, last + "-saved");
        CheckBoth(packed);
        Directory.Move(first, first + "-saved");
        CheckBoth(packed);
        Directory.Move(first + "-saved", first);
        CheckBoth(packed);
        Directory.CreateSymbolicLink(last, last + "-saved");
        Assert.Throws<NotSupportedException>(() => repo.FindReference(name));
        Assert.Throws<NotSupportedException>(() => repo.FindReference(suffix));
        File.Delete(last);
        Directory.Move(last + "-saved", last);
        CheckBoth(loose);
        Parallel.For(0, 32, i => Assert.Equal(loose, repo.FindReference(i % 2 == 0 ? name : suffix)?.Id));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void DeepParentChecksStayIndependentAcrossRepositoriesAfterALinkError(bool sha256, bool full)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var left = new ReaderFixture(sha256, true);
        using var right = new ReaderFixture(sha256, true);
        string suffix = new string('s', 113) + "/" + string.Concat(Enumerable.Repeat("x/", 63)) + "v1";
        string name = "refs/tags/" + suffix;
        string a = Path.Combine(left.DirectoryPath, name);
        string b = Path.Combine(right.DirectoryPath, name);
        string parent = Path.GetDirectoryName(a)!;
        Directory.CreateDirectory(parent);
        Directory.CreateDirectory(Path.GetDirectoryName(b)!);
        File.WriteAllText(a, left.FirstCommitId + "\n");
        File.WriteAllText(b, right.TipId + "\n");
        var options = new RepositoryOptions { FullVerification = full };
        var first = Repository.Open(left.DirectoryPath, options);
        var second = Repository.Open(right.DirectoryPath, options);
        var leftId = ObjectId.Parse(left.FirstCommitId);
        var rightId = ObjectId.Parse(right.TipId);
        Assert.NotEqual(leftId, rightId);

        foreach (var lookup in new[] { name, suffix })
        {
            Assert.Equal(leftId, first.FindReference(lookup)?.Id);
            Assert.Equal(rightId, second.FindReference(lookup)?.Id);
            Directory.Move(parent, parent + "-saved");
            Assert.Null(first.FindReference(lookup));
            Directory.CreateSymbolicLink(parent, Path.GetDirectoryName(b)!);
            Assert.Throws<NotSupportedException>(() => first.FindReference(lookup));
            Assert.Equal(rightId, second.FindReference(lookup)?.Id);
            Assert.Equal(rightId, Repository.Open(right.DirectoryPath, options).FindReference(lookup)?.Id);
            Assert.Throws<NotSupportedException>(() => Repository.Open(left.DirectoryPath, options).FindReference(lookup));
            File.Delete(parent);
            Directory.Move(parent + "-saved", parent);
            Assert.Equal(leftId, first.FindReference(lookup)?.Id);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void FreshDeepLookupsCheckEntireDirectoryNames(bool sha256, bool full)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(sha256, true);
        var options = new RepositoryOptions { FullVerification = full };
        string prefix = new string('s', 110) + "/" + string.Concat(Enumerable.Repeat("x/", 12));
        string tail = string.Concat(Enumerable.Repeat("/x", 50)) + "/v1";
        string parent = Path.Combine(fixture.DirectoryPath, "refs/tags", prefix + "a");
        string other = parent + "b";
        string loose = other + tail;
        Directory.CreateDirectory(Path.GetDirectoryName(parent + tail)!);
        Directory.CreateDirectory(Path.GetDirectoryName(loose)!);
        File.WriteAllText(parent + tail, fixture.TipId + "\n");
        File.WriteAllText(loose, fixture.FirstCommitId + "\n");
        var id = ObjectId.Parse(fixture.FirstCommitId);
        Repository Open() => Repository.Open(fixture.DirectoryPath, options);

        foreach (string start in new[] { "refs/tags/" + prefix, prefix })
        {
            string shorter = start + "a" + tail;
            string longer = start + "ab" + tail;
            var reader = Open();
            Assert.Equal(ObjectId.Parse(fixture.TipId), reader.FindReference(shorter)?.Id);
            Assert.Equal(id, Open().FindReference(longer)?.Id);
            Directory.Move(other, other + "-saved");
            Assert.Null(Open().FindReference(longer));
            Directory.CreateSymbolicLink(other, parent);
            Assert.Equal(ObjectId.Parse(fixture.TipId), Open().FindReference(shorter)?.Id);
            Assert.Throws<NotSupportedException>(() => Open().FindReference(longer));
            File.Delete(other);
            Directory.Move(other + "-saved", other);
            Parallel.For(0, 16, _ =>
            {
                Assert.Equal(ObjectId.Parse(fixture.TipId), reader.FindReference(shorter)?.Id);
                Assert.Equal(id, Open().FindReference(longer)?.Id);
            });
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeepLookupsRejectLinksOnBothSidesOfTheCacheLimit(bool full)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(false, true);
        const int depth = 160;
        string suffix = string.Concat(Enumerable.Repeat("x/", depth)) + "v1";
        string name = "refs/tags/" + suffix;
        string path = Path.Combine(fixture.DirectoryPath, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, fixture.TipId + "\n");
        var options = new RepositoryOptions { FullVerification = full };
        var repo = Repository.Open(fixture.DirectoryPath, options);
        foreach (var lookup in new[] { name, suffix })
        {
            // The fully qualified spelling also probes "tags" as a nested parent.
            int levels = lookup == name ? depth + 1 : depth;
            string root = Path.Combine(fixture.DirectoryPath, lookup == name ? "refs" : "refs/tags");
            var (cached, compact) = RefStore.ParentCapacity(levels, path, root.Length);
            Assert.True(compact);
            Assert.InRange(cached, 2, levels - 1);
            foreach (int level in new[] { 1, cached, cached + 1, levels })
            foreach (bool dangling in new[] { false, true })
            {
                var parent = Path.GetDirectoryName(path)!;
                for (int i = levels; i > level; i--) parent = Path.GetDirectoryName(parent)!;
                for (int i = 0; i < 3; i++) Assert.Equal(ObjectId.Parse(fixture.TipId), repo.FindReference(lookup)?.Id);
                var previous = Repository.Open(fixture.DirectoryPath, options);
                Assert.Equal(ObjectId.Parse(fixture.TipId), previous.FindReference(lookup)?.Id);
                Directory.Move(parent, parent + "-old");
                if (dangling) Assert.Null(repo.FindReference(lookup));
                Directory.CreateSymbolicLink(parent, parent + (dangling ? "-gone" : "-old"));
                Assert.Throws<NotSupportedException>(() => repo.FindReference(lookup));
                Assert.Throws<NotSupportedException>(() => Repository.Open(fixture.DirectoryPath, options).FindReference(lookup));
                GC.KeepAlive(previous);
                File.Delete(parent);
                Directory.Move(parent + "-old", parent);
            }
        }
    }

    [Theory]
    [InlineData("release")]
    [InlineData("release/2026")]
    public void NestedLookupRejectsLinksAtExistingAndMissingDirectories(string component)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(false, true);
        const string name = "refs/tags/release/2026/v1";
        string parent = Path.Combine(fixture.DirectoryPath, "refs/tags", component);
        string path = Path.Combine(fixture.DirectoryPath, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, fixture.TipId + "\n");
        var repo = Repository.Open(fixture.DirectoryPath);
        foreach (var lookup in new[] { name, "release/2026/v1" })
        foreach (bool dangling in new[] { false, true })
        {
            for (int i = 0; i < 3; i++) Assert.Equal(ObjectId.Parse(fixture.TipId), repo.FindReference(lookup)?.Id);
            Directory.Move(parent, parent + "-old");
            if (dangling) Assert.Null(repo.FindReference(lookup));
            Directory.CreateSymbolicLink(parent, parent + (dangling ? "-gone" : "-old"));
            Assert.Throws<NotSupportedException>(() => repo.FindReference(lookup));
            File.Delete(parent);
            Directory.Move(parent + "-old", parent);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task NestedShortNamesCheckEverySpellingAndFollowRemoteHead(bool sha256, bool full)
    {
        using var fixture = new ReaderFixture(sha256, true);
        const string name = "release/2026/v1";
        const string tag = "refs/tags/" + name;
        const string head = "refs/remotes/" + name + "/HEAD";
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = full });
        var id = ObjectId.Parse(fixture.TipId);
        var packed = new GitReference(tag, id);
        var table = Path.Combine(fixture.DirectoryPath, "packed-refs");
        File.WriteAllText(table, $"# pack-refs with: sorted \n{fixture.TipId} {tag}\n");
        Assert.Equal(packed, repo.FindReference(name));
        if (OperatingSystem.IsLinux()) await Task.Delay(1100);
        for (int i = 0; i < 3; i++) Assert.Equal(packed, repo.FindReference(name));
        foreach (string prefix in new[] { "refs/", "refs/heads/", "refs/remotes/" })
        {
            string path = Path.Combine(fixture.DirectoryPath, prefix + name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, fixture.TipId + "\n");
            Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference(name));
            File.Delete(path);
            Assert.Equal(packed, repo.FindReference(name));
        }
        string remote = Path.Combine(fixture.DirectoryPath, head);
        Directory.CreateDirectory(Path.GetDirectoryName(remote)!);
        File.WriteAllText(remote, "ref: " + tag + "\n");
        Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference(name));
        File.Delete(table);
        string local = Path.Combine(fixture.DirectoryPath, "refs/heads/main");
        File.WriteAllText(local, fixture.TipId + "\n");
        File.WriteAllText(remote, "ref: refs/heads/main\n");
        for (int i = 0; i < 3; i++)
            Assert.Equal(new GitReference(head, id, "refs/heads/main"), repo.FindReference(name));
        File.WriteAllText(local, "ref: " + head + "\n");
        Assert.Throws<InvalidDataException>(() => repo.FindReference(name));
        File.Delete(remote);
        Assert.Null(repo.FindReference(name));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RemoteDirectoryCanDisappearAndReturnBetweenLookups(bool sha256, bool full)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = full });
        var main = new GitReference("refs/heads/main", ObjectId.Parse(fixture.TipId));
        var origin = new GitReference("refs/remotes/origin", ObjectId.Parse(fixture.FirstCommitId));
        string remotes = Path.Combine(fixture.DirectoryPath, "refs", "remotes");
        string saved = remotes + "-old";
        Directory.CreateDirectory(saved);
        File.WriteAllText(Path.Combine(saved, "origin"), fixture.FirstCommitId + "\n");
        File.WriteAllText(Path.Combine(saved, "main"), fixture.TipId + "\n");
        for (int pass = 0; pass < 3; pass++)
        {
            Assert.Null(repo.FindReference("origin"));
            Assert.Null(repo.FindReference(origin.Name));
            Assert.Equal(main, repo.FindReference("main"));
            Directory.Move(saved, remotes);
            Assert.Equal(origin, repo.FindReference(origin.Name));
            Assert.Equal(origin, repo.FindReference("origin"));
            Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference("main"));
            Directory.Move(remotes, saved);
            if (!OperatingSystem.IsLinux()) continue;
            if (pass == 1) Assert.Null(repo.FindReference("origin"));
            Directory.CreateSymbolicLink(remotes, pass == 0 ? saved : saved + "-absent");
            Assert.Throws<NotSupportedException>(() => repo.FindReference("origin"));
            Assert.Throws<NotSupportedException>(() => repo.FindReference(origin.Name));
            File.Delete(remotes);
        }
    }

    [Theory]
    [InlineData(false, "heads", "main", "v1")]
    [InlineData(true, "heads", "main", "v1")]
    [InlineData(false, "tags", "v1", "main")]
    [InlineData(true, "tags", "v1", "main")]
    public void ShortAndQualifiedLookupsRecheckBothNamespacesAfterPruningOne(
        bool sha256, string missing, string name, string sibling)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var packed = repo.FindReference(name)!;
        var other = repo.FindReference(sibling)!;
        var path = Path.Combine(fixture.DirectoryPath, "refs", missing);
        Directory.Delete(path);
        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(packed, repo.FindReference(name));
            Assert.Equal(other, repo.FindReference(other.Name));
        }

        Directory.CreateDirectory(path);
        File.WriteAllText(Path.Combine(path, name), fixture.FirstCommitId + "\n");
        var loose = new GitReference(packed.Name, ObjectId.Parse(fixture.FirstCommitId));
        Assert.Equal(loose, repo.FindReference(packed.Name));
        Assert.Equal(loose, repo.FindReference(name));

        if (!OperatingSystem.IsLinux()) return;
        string present = Path.GetDirectoryName(Path.Combine(fixture.DirectoryPath, other.Name))!;
        Directory.Move(present, present + "-old");
        Directory.CreateSymbolicLink(present, present + "-old");
        Assert.Throws<NotSupportedException>(() => repo.FindReference(other.Name));
        Assert.Throws<NotSupportedException>(() => repo.FindReference(name));
    }

    [Theory]
    [InlineData("main", "refs/heads", false)]
    [InlineData("refs/heads/main", "refs/heads", true)]
    [InlineData("v1", "refs/tags", true)]
    [InlineData("refs/tags/v1", "refs/tags", false)]
    [InlineData("main", "refs", true)]
    [InlineData("refs/heads/main", "refs", false)]
    public void PrunedParentReplacedByALinkIsRejected(string name, string parent, bool dangling)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(false, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var expected = repo.FindReference(name);
        Assert.NotNull(expected);
        string path = Path.Combine(fixture.DirectoryPath, parent);
        Directory.Move(path, path + "-old");
        for (int i = 0; i < 3; i++) Assert.Equal(expected, repo.FindReference(name));

        Directory.CreateSymbolicLink(path, path + (dangling ? "-missing" : "-old"));
        Assert.Throws<NotSupportedException>(() => repo.FindReference(name));
    }

    [Theory]
    [InlineData("main", false)]
    [InlineData("refs/heads/main", true)]
    public void PruningHeadsStillRequiresCheckingTheRoot(string name, bool sha256)
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath);
        var packed = new GitReference("refs/heads/main", ObjectId.Parse(fixture.TipId));
        string root = Path.Combine(fixture.DirectoryPath, "refs");
        string heads = Path.Combine(root, "heads");
        Directory.Delete(heads);
        for (int i = 0; i < 3; i++) Assert.Equal(packed, repo.FindReference(name));

        // The link leads to the same missing leaf as the original directory.
        Directory.Move(root, root + "-old");
        Directory.CreateSymbolicLink(root, root + "-old");
        Assert.Throws<NotSupportedException>(() => repo.FindReference(name));
        File.Delete(root);
        for (int i = 0; i < 3; i++) Assert.Equal(packed, repo.FindReference(name));

        Directory.CreateDirectory(heads);
        File.WriteAllText(Path.Combine(heads, "main"), fixture.FirstCommitId + "\n");
        Assert.Equal(new GitReference(packed.Name, ObjectId.Parse(fixture.FirstCommitId)), repo.FindReference(name));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void RecreatedNamespaceCanMakeAPackedBranchAmbiguous(bool sha256, bool full)
    {
        using var fixture = new ReaderFixture(sha256, true);
        var repo = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = full });
        string root = Path.Combine(fixture.DirectoryPath, "refs");
        Directory.Move(root, root + "-old");
        for (int i = 0; i < 3; i++) Assert.Equal(fixture.TipId, repo.ResolveCommit("main").ToString());

        string tags = Directory.CreateDirectory(Path.Combine(root, "tags")).FullName;
        File.WriteAllText(Path.Combine(tags, "main"), fixture.TipId + "\n");
        Assert.Throws<AmbiguousRevisionException>(() => repo.FindReference("main"));
        Assert.Equal(fixture.TipId, repo.ResolveCommit("refs/heads/main").ToString());
    }

    [Fact]
    public async Task SettledTableSeesRenamesOverridesAndLinksAndRechecksPreservedTimes()
    {
        if (!OperatingSystem.IsLinux()) return;
        using var fixture = new ReaderFixture(false, true);
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        var stamp = File.GetLastWriteTimeUtc(path);
        string branch = Path.Combine(fixture.DirectoryPath, "refs", "heads", "main");
        string previous = File.ReadAllText(path);
        var repo = Repository.Open(fixture.DirectoryPath);
        var full = Repository.Open(fixture.DirectoryPath, new RepositoryOptions { FullVerification = true });
        Assert.Equal(fixture.TipId, repo.ResolveCommit("main").ToString());
        await Task.Delay(1100);
        Assert.Equal(fixture.TipId, repo.ResolveCommit("main").ToString());
        Assert.Null(repo.FindReference("refs/heads/absent"));
        Assert.Null(repo.FindReference("refs/heads/absent"));
        Assert.Equal(fixture.TipId, repo.ResolveCommit("refs/heads/main").ToString());
        Assert.Equal(fixture.TipId, repo.ResolveCommit("refs/heads/main").ToString());
        var heads = Path.GetDirectoryName(branch)!;
        var directoryTime = Directory.GetLastWriteTimeUtc(heads);
        File.WriteAllText(branch, fixture.TaggedCommitId + "\n");
        Directory.SetLastWriteTimeUtc(heads, directoryTime);
        Assert.Equal(fixture.TaggedCommitId, repo.ResolveCommit("refs/heads/main").ToString());
        Assert.Equal(fixture.TaggedCommitId, repo.ResolveCommit("main").ToString());
        File.Delete(branch);
        for (int i = 0; i < 3; i++) Assert.Equal(fixture.TipId, repo.ResolveCommit("main").ToString());
        File.WriteAllText(path, previous.Replace(fixture.TipId, fixture.FirstCommitId, StringComparison.Ordinal));
        File.SetLastWriteTimeUtc(path, stamp);
        Assert.Equal(fixture.FirstCommitId, full.ResolveCommit("main").ToString());
        await Task.Delay(1100);
        Assert.Equal(fixture.FirstCommitId, repo.ResolveCommit("main").ToString());
        Assert.Equal(fixture.FirstCommitId, repo.ResolveCommit("refs/heads/main").ToString());
        await Task.Delay(1100);
        Assert.Equal(fixture.FirstCommitId, repo.ResolveCommit("main").ToString());
        Assert.Equal(fixture.FirstCommitId, repo.ResolveCommit("refs/heads/main").ToString());
        File.WriteAllText(path + ".lock", previous);
        File.SetLastWriteTimeUtc(path + ".lock", stamp);
        File.Move(path + ".lock", path, true);
        Assert.Equal(fixture.TipId, repo.ResolveCommit("refs/heads/main").ToString());
        File.Move(path, path + ".bak");
        File.CreateSymbolicLink(path, path + ".bak");
        Assert.Throws<NotSupportedException>(() => repo.Resolve("refs/heads/main"));
        Assert.Throws<NotSupportedException>(() => repo.Resolve("main"));
    }
}
