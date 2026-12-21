using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class ReleaseReportTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FollowsTheCurrentVersionRunThroughAMergeAndATagMove(bool sha256)
    {
        using var graph = new Releases(sha256);
        var repo = Repository.Open(graph.Fixture.DirectoryPath);
        var release = repo.ResolveCommit("v1");
        var tip = repo.ResolveCommit("main");
        Assert.Equal("v1", repo.DescribeTag(tip));
        Assert.Equal([graph.Revert, graph.Rename, graph.Bump],
            repo.WalkRange(release, tip).Where(c => c.Parents.Count < 2).Select(c => c.Id));
        Assert.Equal(["new name", "new path\t\nü", "old name", "old path\t\nü"],
            repo.Compare(release, tip).Select(c => c.Path.ToString()));
        var exact = repo.Compare(release, tip, new GitCompareOptions { Renames = GitRenameDetection.Exact });
        Assert.Equal([GitChangeKind.Renamed, GitChangeKind.Added, GitChangeKind.Deleted], exact.Select(c => c.Kind));
        var edited = repo.Compare(release, tip, new GitCompareOptions { Renames = GitRenameDetection.Similarity });
        Assert.Equal([100, 75], edited.Select(c => c.Similarity!.Value));
        Assert.Equal(graph.Rename, repo.ResolveCommit("main^2"));

        // The tip and release have the same version but an intervening bump
        // ends the current run. Cache file content by blob ID across snapshots.
        var cache = new Dictionary<ObjectId, string>();
        var version = new GitPath("version");
        string Version(ObjectId id)
        {
            var blob = repo.FindEntry(id, version)!.Value.Id;
            if (!cache.TryGetValue(blob, out var text))
                cache.Add(blob, text = repo.ReadText(id, version));
            return text;
        }

        Assert.Equal(Version(release), Version(tip));
        var run = repo.WalkFirstParent(tip, 10).TakeWhile(c => Version(c.Id) == "1\n");
        Assert.Equal(graph.Revert, run.Last().Id);
        Assert.Equal(2, cache.Count);

        graph.SetTag(graph.Revert);
        Assert.Equal(graph.Revert, repo.ResolveCommit("v1"));
        Assert.Equal([tip, graph.Rename], repo.WalkRange(graph.Revert, tip).Select(c => c.Id));
        Assert.Equal(3, repo.WalkRange(release, tip).Count(c => c.Parents.Count == 1));

        File.WriteAllText(Path.Combine(graph.Fixture.DirectoryPath, "shallow"), graph.Revert + "\n");
        Assert.Equal([tip, graph.Revert], repo.WalkFirstParent(tip, 2).Select(c => c.Id));
        Assert.Throws<ShallowHistoryException>(() => repo.WalkRange(release, tip).ToArray());
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PackedReleaseReportMatchesGit(bool sha256)
    {
        using var graph = new Releases(sha256);
        var directory = graph.Fixture.DirectoryPath;
        var repo = Repository.Open(directory);
        await GitCli.RunAsync(directory, "fsck", "--strict");
        await GitCli.RunAsync(directory, "repack", "-adf");
        var tip = repo.ResolveCommit("main");
        var release = repo.ResolveCommit("v1");
        foreach (var start in new[] { release, graph.Revert })
        {
            graph.SetTag(start);
            Assert.Equal(start, repo.ResolveCommit("v1"));
            var ids = await GitCli.RunAsync(directory, "log", "--no-merges", "--format=%H", "v1..main");
            var commits = repo.WalkRange(start, tip).Where(c => c.Parents.Count == 1).ToArray();
            Assert.Equal(Encoding.ASCII.GetString(ids).Split('\n', StringSplitOptions.RemoveEmptyEntries),
                commits.Select(c => c.Id.ToString()));
            foreach (var commit in commits.Append(repo.ReadCommit(release)))
            {
                ObjectId? parent = commit.Parents.Count == 0 ? null : commit.Parents[0];
                await GitChecks.AssertRawDiff(graph.Fixture, repo, parent, commit.Id, null, "--no-renames");
                await GitChecks.AssertRawDiff(graph.Fixture, repo, parent, commit.Id,
                    new GitCompareOptions { Renames = GitRenameDetection.Exact }, "-M100%");
                await GitChecks.AssertRawDiff(graph.Fixture, repo, parent, commit.Id,
                    new GitCompareOptions { Renames = GitRenameDetection.Similarity }, "-M50%");
            }
        }
        File.WriteAllText(Path.Combine(directory, "shallow"), graph.Rename + "\n");
        Assert.Throws<ShallowHistoryException>(() => repo.WalkRange(release, tip).ToArray());
    }

    private sealed class Releases : IDisposable
    {
        internal readonly ReaderFixture Fixture;
        internal readonly ObjectId Bump, Revert, Rename;

        internal Releases(bool sha256)
        {
            Fixture = new ReaderFixture(sha256, false, empty: true);
            var first = Fixture.WriteLoose("blob", "1\n"u8.ToArray());
            var second = Fixture.WriteLoose("blob", "2\n"u8.ToArray());
            var content = Fixture.WriteLoose("blob", "content\n"u8.ToArray());
            var source = Fixture.WriteLoose("blob", "1\n2\n3\n4\n"u8.ToArray());
            var edited = Fixture.WriteLoose("blob", "1\n2\n3\n5\n"u8.ToArray());
            var original = Tree("old name", first);
            var renamed = Tree("new name", first);
            var release = Commit("Release", original, 100);
            Bump = Commit("Bump", Tree("old name", second), 200, release);
            Rename = Commit("Rename", renamed, 300, release);
            Revert = Commit("Revert", original, 400, Bump);
            var tip = Commit("Merge", renamed, 500, Revert, Rename);
            File.WriteAllText(Path.Combine(Fixture.DirectoryPath, "refs/heads/main"), tip + "\n");
            SetTag(release);

            string Tree(string name, string version) => Fixture.WriteLoose("tree", [
                .. Encoding.UTF8.GetBytes($"100644 {name}\0"), .. Convert.FromHexString(content),
                .. Encoding.UTF8.GetBytes($"100644 {name[..3]} path\t\nü\0"),
                .. Convert.FromHexString(name == "old name" ? source : edited),
                .. "100644 version\0"u8, .. Convert.FromHexString(version)
            ]);
        }

        internal void SetTag(ObjectId commit)
        {
            var data = $"object {commit}\ntype commit\ntag v1\ntagger A <a@example.org> 1700000100 +0000\n\nRelease\n";
            var id = Fixture.WriteLoose("tag", Encoding.UTF8.GetBytes(data));
            File.WriteAllText(Path.Combine(Fixture.DirectoryPath, "refs/tags/v1"), id + "\n");
        }

        private ObjectId Commit(string subject, string tree, int time, params ObjectId[] parents)
        {
            var who = FormattableString.Invariant($"A <a@example.org> {1700000000 + time} +0000");
            var lines = string.Concat(parents.Select(p => $"parent {p}\n"));
            var data = $"tree {tree}\n{lines}author {who}\ncommitter {who}\n\n{subject}\n";
            return ObjectId.Parse(Fixture.WriteLoose("commit", Encoding.UTF8.GetBytes(data)));
        }

        public void Dispose() => Fixture.Dispose();
    }
}
