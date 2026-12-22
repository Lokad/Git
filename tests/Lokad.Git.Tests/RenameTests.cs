using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class RenameTests
{
    private static GitCompareOptions Exact => new() { Renames = GitRenameDetection.Exact };
    private static GitCompareOptions Edited(int threshold = 50) =>
        new() { Renames = GitRenameDetection.Similarity, SimilarityThreshold = threshold };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExactMatchesPreferTheSameBasenameWithoutReadingBlobs(bool sha256)
    {
        using var f = new ReaderFixture(sha256, false);
        var absent = new string('1', sha256 ? 64 : 40);
        var from = Commit(f, ("100644 a", absent), ("100644 b", absent), ("120000 link", absent));
        var to = Commit(f, ("40000 dir", Tree(f, ("100755 b", absent), ("100644 c", absent))),
            ("100644 file", absent));
        var repo = Repository.Open(f.DirectoryPath);
        Assert.Equal(6, repo.Compare(from, to).Count());
        var moves = repo.Compare(from, to, Exact).ToArray();
        Assert.Equal(["dir/b", "dir/c", "file", "link"], moves.Select(c => c.Path.ToString()));
        Assert.Equal(["b", "a"], moves.Take(2).Select(c => c.Before!.Value.Path.ToString()));
        Assert.All(moves.Take(2), c =>
        {
            Assert.Equal(GitChangeKind.Renamed, c.Kind);
            Assert.Equal(100, c.Similarity);
            Assert.Equal(c.Before!.Value.Id, c.After!.Value.Id);
        });
        Assert.Equal(GitFileMode.Executable, moves[0].After!.Value.Mode);
        Assert.Equal(GitChangeKind.Added, moves[2].Kind);
        Assert.Equal(GitChangeKind.Deleted, moves[3].Kind);
        Assert.Equal(moves, repo.Compare(from, to, Edited(100)));
        Assert.Equal(moves, repo.Compare(from, to, Edited()));
        Assert.All(repo.Compare(null, to, Exact), c => Assert.Equal(GitChangeKind.Added, c.Kind));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ScoresLinesAndBinaryFragmentsAndSelectsStrongestMatchesFirst(bool sha256)
    {
        using var f = new ReaderFixture(sha256, false);
        var repo = Repository.Open(f.DirectoryPath);
        string Blob(string value) => f.WriteLoose("blob", Encoding.ASCII.GetBytes(value));
        var from = Commit(f, ("100644 a", Blob("a\nb\nc\nd\n")), ("100644 b", Blob("a\nb\nc\ne\n")),
            ("100644 bin", Blob(new string('\0', 100))));
        var to = Commit(f, ("100644 c", Blob("a\nb\nx\nd\n")), ("100644 d", Blob("a\nb\nx\ne\n")),
            ("100644 file", Blob(new string('\0', 90) + "0123456789")));
        var renames = repo.Compare(from, to, Edited(64)).ToArray();
        Assert.Equal(["a", "b", "bin"], renames.Select(c => c.Before!.Value.Path.ToString()));
        Assert.Equal(["c", "d", "file"], renames.Select(c => c.After!.Value.Path.ToString()));
        Assert.Equal([75, 75, 64], renames.Select(c => c.Similarity!.Value));
        Assert.Equal(4, repo.Compare(from, to, Edited(65)).Count());
        Assert.Equal(4, repo.Compare(from, to, Edited(75)).Count());
        Assert.Equal(6, repo.Compare(from, to, Edited(76)).Count());
        Assert.Equal(6, repo.Compare(from, to, Exact).Count());
    }

    [Fact]
    public void KeepsRawNamesDistinctAndCountsEveryBlobOnlyOnce()
    {
        using var f = new ReaderFixture(false, false);
        var repo = Repository.Open(f.DirectoryPath);
        var old = f.WriteLoose("blob", "A\nB\nC\nD\n"u8.ToArray());
        var edited = f.WriteLoose("blob", "A\nB\nC\nX\n"u8.ToArray());
        var a = Commit(f, ("100644 a", old), ("100644 b", old));
        var bytes = Convert.FromHexString(edited);
        var tree = f.WriteLoose("tree", [
            .. "100644 "u8, 254, 0, .. bytes,
            .. "100644 "u8, 255, 0, .. bytes
        ]);
        var b = ObjectId.Parse(f.WriteLoose("commit", Encoding.UTF8.GetBytes($"tree {tree}\n" +
            "author A <a> 1 +0000\ncommitter B <b> 2 +0000\n\ncommit\n")));
        var options = new GitCompareOptions { Renames = GitRenameDetection.Similarity, MaxBlobReads = 2 };
        var changes = repo.Compare(a, b, options).ToArray();
        Assert.Equal([new GitPath([254]), new GitPath([255])], changes.Select(c => c.Path));
        Assert.Equal(["a", "b"], changes.Select(c => c.Before!.Value.Path.ToString()));
        Assert.All(changes, c => Assert.Equal(75, c.Similarity));
    }

    [Fact]
    public void ReportsLimitsBeforeReturningAnyPartialResults()
    {
        using var f = new ReaderFixture(false, false);
        var repo = Repository.Open(f.DirectoryPath);
        var a = Commit(f, ("100644 a", f.BlobId), ("100644 b", f.TaggedBlobId));
        var b = Commit(f, ("100644 c", f.BlobId), ("100644 d", f.WriteLoose("blob", "text\n"u8.ToArray())));
        var limits = new[]
        {
            new GitCompareOptions { Renames = GitRenameDetection.Exact, MaxMemoryBytes = 10 },
            new GitCompareOptions { Renames = GitRenameDetection.Similarity, MaxCandidatePairs = 0 },
            new GitCompareOptions { Renames = GitRenameDetection.Similarity, MaxBlobReads = 1 },
            new GitCompareOptions { Renames = GitRenameDetection.Similarity, MaxMemoryBytes = 4200 }
        };
        var errors = limits.Select(limit =>
            Assert.Throws<GitRenameLimitException>(() => repo.Compare(a, b, limit).First()).Limit);
        Assert.Equal(["MaxMemoryBytes", "MaxCandidatePairs", "MaxBlobReads", "MaxMemoryBytes"], errors);
        Assert.Throws<ArgumentOutOfRangeException>(() => repo.Compare(a, b, Edited(0)).ToList());
        Assert.Throws<ArgumentOutOfRangeException>(() => repo.Compare(a, b, Edited(101)).ToList());
        using var cancellation = new CancellationTokenSource();
        var changes = repo.Compare(a, b, Edited(), cancellation.Token);
        cancellation.Cancel();
        Assert.Throws<OperationCanceledException>(() => changes.ToList());
        Assert.Equal(3, repo.Compare(a, b, Edited()).Count());
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RawChangesMatchGitInBothDirections(bool sha256)
    {
        using var f = new ReaderFixture(sha256, false);
        var repo = Repository.Open(f.DirectoryPath);
        var empty = f.WriteLoose("blob", []);
        var from = Commit(f, ("100644 a", f.BlobId), ("100644 b", f.BlobId),
            ("100644 empty", empty), ("100644 old name", f.WriteLoose("blob", "first\nsecond\nlast\n"u8.ToArray())),
            ("120000 symlink", f.TaggedBlobId));
        var child = Tree(f, ("100755 b", f.BlobId), ("100644 c", f.BlobId),
            ("100644 new\tname\nü", f.WriteLoose("blob", "first\nsecond\nedit\n"u8.ToArray())));
        var to = Commit(f, ("40000 folder", child), ("120000 link", f.TaggedBlobId), ("100644 new empty", empty));
        foreach (var (a, b) in new[] { (from, to), (to, from) })
        foreach (var (options, flag) in new (GitCompareOptions?, string)[]
                 { (null, "--no-renames"), (Exact, "-M100%"), (Edited(72), "-M72%"), (Edited(73), "-M73%") })
            await GitChecks.AssertRawDiff(f, repo, a, b, options, flag);
    }

    [GitTheory]
    [InlineData("competing", "b>x a>y", "y>a x>b")]
    [InlineData("duplicates", "b>b a>c", "b>a c>b")]
    [InlineData("isolated", "a>y", "y>a")]
    public async Task SimilarityAtHalfPreservesGitPathOrderAndMoveEndpoints(string scenario, string forward, string reverse)
    {
        using var f = new ReaderFixture(false, false);
        var repo = Repository.Open(f.DirectoryPath);
        // Half of the lines are shared by all candidates. Edits replace only the last line.
        static string Content(char mark, char last) => string.Concat(Enumerable.Range(0, 12)
            .Select(i => $"{(i < 6 ? 'c' : i < 11 ? mark : last)}{i:00}\n"));
        var a = Content('a', 'a');
        var (from, to) = scenario switch
        {
            "competing" => (TestCommits.Commit(repo, [], ("old/a", a), ("old/b", Content('b', 'b'))),
                TestCommits.Commit(repo, [], ("new/x", Content('b', 'x')), ("new/y", Content('a', 'y')))),
            "duplicates" => (TestCommits.Commit(repo, [], ("old/a", a), ("old/b", a)),
                TestCommits.Commit(repo, [], ("new/b", a), ("new/c", a))),
            _ => (TestCommits.Commit(repo, [], ("old/a", a)), TestCommits.Commit(repo, [], ("new/y", Content('a', 'y'))))
        };
        foreach (var (before, after, expected, prefix) in new[] { (from, to, forward, "old/"), (to, from, reverse, "new/") })
        {
            await GitChecks.AssertRawDiff(f, repo, before, after, Edited(), "-M50%");
            var moves = repo.Compare(before, after, Edited()).ToArray();
            Assert.Equal(expected, string.Join(" ", moves.Select(c => $"{c.Before!.Value.Path.FileName}>{c.Path.FileName}")));
            bool Matches(GitPath path) => path.ToString().StartsWith(prefix, StringComparison.Ordinal);
            Assert.DoesNotContain(moves, c => Matches(c.Path));
            var paths = moves.SelectMany(c => new[] { c.Before!.Value.Path, c.After!.Value.Path });
            Assert.Contains(paths, Matches);
            Assert.Equal(prefix + expected[0], paths.First(Matches).ToString());
        }
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GrowingFromTenToTwentyTwoLinesDoesNotPairAMove(bool reverse)
    {
        using var f = new ReaderFixture(false, false);
        var repo = Repository.Open(f.DirectoryPath);
        var a = TestCommits.Commit(repo, [], ("old/x", Lines(10)));
        var b = TestCommits.Commit(repo, [], ("new/x", Lines(22)));
        if (reverse) (a, b) = (b, a);
        await GitChecks.AssertRawDiff(f, repo, a, b, Edited(), "-M50%");
        var changes = repo.Compare(a, b, Edited()).ToArray();
        Assert.Equal(["new/x", "old/x"], changes.Select(c => c.Path.ToString()));
        Assert.Equal(repo.Compare(a, b), changes);
    }

    [GitTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SimilarityPrefersSharedBytesWhereGitMatchesBasenames(bool reverse)
    {
        using var f = new ReaderFixture(false, false);
        var repo = Repository.Open(f.DirectoryPath);
        var a = TestCommits.Commit(repo, [], ("old/a", Lines(8)), ("old/b", Lines(9)));
        var b = TestCommits.Commit(repo, [], ("new/a", Lines(10)));
        if (reverse) (a, b) = (b, a);
        var git = await GitCli.RunAsync(f.DirectoryPath, "diff-tree", "--no-commit-id", "-r",
            "--name-status", "-M50%", a.ToString(), b.ToString());
        Assert.Equal(reverse ? "R080\tnew/a\told/a\nA\told/b\n" : "R080\told/a\tnew/a\nD\told/b\n",
            Encoding.UTF8.GetString(git));

        var changes = repo.Compare(a, b, Edited()).ToArray();
        var move = Assert.Single(changes, c => c.Kind == GitChangeKind.Renamed);
        Assert.Equal(90, move.Similarity);
        Assert.Equal(reverse ? "new/a" : "old/b", move.Before!.Value.Path.ToString());
        Assert.Equal(reverse ? "old/b" : "new/a", move.After!.Value.Path.ToString());
        Assert.Equal(reverse ? ["old/a", "old/b"] : ["new/a", "old/a"], changes.Select(c => c.Path.ToString()));
        var endpoints = changes.SelectMany(c => new[] { c.Before?.Path, c.After?.Path }).OfType<GitPath>();
        Assert.True(endpoints.ToHashSet().SetEquals(repo.Compare(a, b).Select(c => c.Path)));
    }

    private static string Lines(int count) =>
        string.Concat(Enumerable.Range(1, count).Select(i => $"line {i:00}\n"));

    private static string Tree(ReaderFixture f, params (string Entry, string Id)[] entries)
    {
        using var data = new MemoryStream();
        foreach (var entry in entries)
        {
            data.Write(Encoding.UTF8.GetBytes(entry.Entry));
            data.WriteByte(0);
            data.Write(Convert.FromHexString(entry.Id));
        }
        return f.WriteLoose("tree", data.ToArray());
    }

    private static ObjectId Commit(ReaderFixture f, params (string Entry, string Id)[] entries) =>
        ObjectId.Parse(f.WriteLoose("commit", Encoding.UTF8.GetBytes($"tree {Tree(f, entries)}\n" +
            "author A <a> 1 +0000\ncommitter B <b> 2 +0000\n\ncommit\n")));
}
