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
            await AssertRaw(f, repo, a, b, options, flag);
    }

    internal static async Task AssertRaw(ReaderFixture f, Repository repo, ObjectId? a, ObjectId b,
        GitCompareOptions? options, string flag)
    {
        string[] endpoints = a.HasValue ? [a.Value.ToString(), b.ToString()] : ["--root", b.ToString()];
        var expected = await GitCli.RunAsync(f.DirectoryPath,
            ["diff-tree", "-r", "--raw", "--no-commit-id", "--no-abbrev", "-z", flag, .. endpoints]);
        using var output = new MemoryStream();
        string Mode(GitTreeEntry? e) => Convert.ToString((int)(e?.Mode ?? 0), 8).PadLeft(6, '0');
        string Id(GitTreeEntry? e) => e?.Id.ToString() ?? new string('0', b.ToString().Length);
        foreach (var c in repo.Compare(a, b, options))
        {
            var status = c.Kind switch
            {
                GitChangeKind.Added => "A",
                GitChangeKind.Deleted => "D",
                GitChangeKind.TypeChanged => "T",
                GitChangeKind.Renamed => FormattableString.Invariant($"R{c.Similarity:000}"),
                _ => "M"
            };
            output.Write(Encoding.ASCII.GetBytes($":{Mode(c.Before)} {Mode(c.After)} {Id(c.Before)} {Id(c.After)} {status}\0"));
            if (c.Kind == GitChangeKind.Renamed)
            {
                output.Write(c.Before!.Value.Path.Bytes);
                output.WriteByte(0);
            }
            output.Write(c.Path.Bytes);
            output.WriteByte(0);
        }
        Assert.Equal(expected, output.ToArray());
    }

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
