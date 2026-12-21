using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class FixtureInteropTests
{
    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task MultiPackIndexDoesNotHideNewPacksAndBlocksConsolidation(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: true);
        var root = fixture.DirectoryPath;
        await GitCli.RunAsync(root, "multi-pack-index", "write");
        var repo = Repository.Open(root);
        var extra = PackFixture.Blob("published later"u8.ToArray(), sha256);
        var id = ObjectId.Parse(extra.Id);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(id));
        PackFixture.Write(Path.Combine(root, "objects", "pack"), sha256, [extra]);

        Assert.Throws<NotSupportedException>(() => repo.Repack());
        using var obj = repo.ReadObject(id);
        Assert.Equal(extra.Data.Length, obj.Length);
        Assert.Equal(fixture.TipId, repo.Resolve("HEAD").ToString());
        await GitCli.RunAsync(root, "multi-pack-index", "verify");
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task FollowsGitDeepeningABareCloneWithoutReopening(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: true);
        string clone = Path.Combine(fixture.DirectoryPath, "shallow clone.git");
        await GitCli.RunAsync(fixture.DirectoryPath, "clone", "--bare", "--no-local", "--depth=1",
            fixture.DirectoryPath, clone);

        var repository = Repository.Open(clone);
        Assert.True(repository.IsBare);
        var tip = repository.ResolveCommit("main");
        Assert.Equal(fixture.TipId, tip.ToString());
        Assert.True(repository.IsShallow(tip));
        Assert.Equal([ObjectId.Parse(fixture.TaggedCommitId)], repository.ReadCommit(tip).Parents);
        Assert.Throws<ShallowHistoryException>(() => repository.Resolve("HEAD^"));
        Assert.Null(repository.FindReference("v1"));

        var path = new GitPath(ReaderFixture.FilePath);
        using var snapshot = repository.OpenFile(tip, path);
        await GitCli.RunAsync(clone, "fetch", "--unshallow", "--tags", "origin");
        Assert.False(repository.IsShallow(tip));
        var release = repository.ResolveCommit("v1");
        Assert.Equal(release, repository.Resolve("HEAD^"));
        Assert.Equal(fixture.TaggedCommitId, release.ToString());
        var pair = repository.ReadCommitPair("v1", "main");
        Assert.Equal((release, tip), (pair.From.Id, pair.To.Id));
        Assert.Equal("v1", repository.DescribeTag(tip));
        Assert.Equal(Encoding.UTF8.GetString(ReaderFixture.TaggedFileContent), repository.ReadText(release, path));
        var expected = await GitCli.RunAsync(clone, "diff", "--no-renames", "--name-only", "-z", "v1", "main");
        var changes = repository.Compare(release, tip).Select(c => c.Path + "\0");
        Assert.Equal(expected, Encoding.UTF8.GetBytes(string.Concat(changes)));
        using var bytes = new MemoryStream();
        snapshot.CopyTo(bytes);
        Assert.Equal(ReaderFixture.FileContent, bytes.ToArray());
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EveryObjectMatchesGitAcrossRepack(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: false);
        var repository = Repository.Open(fixture.DirectoryPath);
        await VerifyAsync();

        using var retained = repository.ReadObject(ObjectId.Parse(fixture.BlobId));
        await GitCli.RunAsync(fixture.DirectoryPath, "repack", "-adf");
        await GitCli.RunAsync(fixture.DirectoryPath, "pack-refs", "--all");
        Assert.All(fixture.Objects, obj => Assert.False(File.Exists(
            Path.Combine(fixture.DirectoryPath, "objects", obj.Id[..2], obj.Id[2..]))));
        await VerifyAsync();

        using var bytes = new MemoryStream();
        retained.Content.CopyTo(bytes);
        Assert.Equal(ReaderFixture.FileContent, bytes.ToArray());

        async Task VerifyAsync()
        {
            Assert.Equal(fixture.TipId, repository.Resolve("main").ToString());
            Assert.Equal(fixture.FirstCommitId, repository.Resolve("light").ToString());
            var annotated = repository.Resolve("v1");
            Assert.Equal(fixture.TagId, annotated.ToString());
            Assert.Equal(fixture.TaggedCommitId, repository.ResolveCommit("v1").ToString());

            var reachable = new HashSet<ObjectId> { annotated };
            foreach (var revision in new[] { "main", "v1", "light" })
            {
                var commit = repository.ResolveCommit(revision);
                reachable.Add(commit);
                reachable.Add(repository.ReadCommit(commit).TreeId);
                var tree = await GitCli.RunAsync(fixture.DirectoryPath, "ls-tree", "-rtz", revision);
                foreach (var line in Encoding.UTF8.GetString(tree).Split('\0', StringSplitOptions.RemoveEmptyEntries))
                {
                    var path = new GitPath(line[(line.IndexOf('\t') + 1)..]);
                    var entry = repository.FindEntry(commit, path);
                    Assert.NotNull(entry);
                    var mode = Convert.ToString((int)entry.Value.Mode, 8).PadLeft(6, '0');
                    var type = entry.Value.Kind.ToString().ToLowerInvariant();
                    Assert.Equal(line, $"{mode} {type} {entry.Value.Id}\t{entry.Value.Path}");
                    reachable.Add(entry.Value.Id);
                }
            }
            Assert.True(reachable.SetEquals(fixture.Objects.Select(obj => ObjectId.Parse(obj.Id))));

            // --batch-all-objects emits a header and binary payload for each object in ID order.
            var expected = await GitCli.RunAsync(fixture.DirectoryPath, "cat-file", "--batch", "--batch-all-objects");
            using var actual = new MemoryStream();
            foreach (var obj in fixture.Objects.OrderBy(o => o.Id, StringComparer.Ordinal))
            {
                var id = ObjectId.Parse(obj.Id);
                Assert.Equal(id, repository.Resolve(obj.Id[..9]));
                using var value = repository.ReadObject(id);
                var type = value.Kind.ToString().ToLowerInvariant();
                var header = FormattableString.Invariant($"{value.Id} {type} {value.Length}\n");
                actual.Write(Encoding.ASCII.GetBytes(header));
                value.Content.CopyTo(actual);
                actual.WriteByte((byte)'\n');
            }
            Assert.Equal(expected, actual.ToArray());
        }
    }
}
