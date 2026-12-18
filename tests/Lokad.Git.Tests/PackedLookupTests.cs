using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class PackedLookupTests
{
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

    [Fact]
    public async Task ShortNamePairsUseOneVersionAcrossDistantRecords()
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
                var (a, b) = repo.ReadCommitPair("alpha", "beta");
                Assert.Equal(a.Id, b.Id);
            }
        }
        finally { await changes; }
    }
}
