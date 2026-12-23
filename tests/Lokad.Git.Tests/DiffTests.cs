using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class DiffTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-diff-");
    private string Root => _root.FullName;
    private void Put(string name, string text) => File.WriteAllText(Path.Combine(Root, name), text);
    public void Dispose() => _root.DeleteFixture();

    [Fact]
    public void EditsReconstructRandomDocumentsWithMinimalLineCounts()
    {
        var random = new Random(1729);
        int[] Document() => Enumerable.Range(0, random.Next(24)).Select(_ => random.Next(5)).ToArray();
        TextLines Lines(int[] values) => new(Encoding.UTF8.GetBytes(string.Concat(values.Select(i => i + "\n"))), default);
        for (int pass = 0; pass < 1000; pass++)
        {
            var a = Document();
            var b = Document();
            var edits = Lines(a).Changes(Lines(b), default);
            int x = 0, y = 0, cost = 0;
            foreach (var e in edits)
            {
                Assert.Equal(a[x..e.Start], b[y..e.NewStart]);
                cost += e.End - e.Start + e.NewEnd - e.NewStart;
                x = e.End;
                y = e.NewEnd;
            }
            Assert.Equal(a[x..], b[y..]);
            var lengths = new int[a.Length + 1, b.Length + 1];
            for (int i = 0; i < a.Length; i++)
                for (int j = 0; j < b.Length; j++)
                    lengths[i + 1, j + 1] = a[i] == b[j] ? lengths[i, j] + 1 :
                        Math.Max(lengths[i, j + 1], lengths[i + 1, j]);
            Assert.Equal(a.Length + b.Length - 2 * lengths[a.Length, b.Length], cost);
        }
    }

    [Fact]
    public void BinaryProbeUsesExactlyTheFirstEightThousandBytesAcrossSpilledBlobs()
    {
        var repo = Repository.Init(Root);
        string suffix = new string('x', 1 << 20);
        Put("inside", new string('a', 7999) + "\0" + suffix);
        Put("outside", new string('a', 8000) + "\0" + suffix);
        repo.StageAll();
        var first = repo.Commit(Author, Actor, "before"u8);
        Put("inside", new string('b', 7999) + "\0" + suffix);
        Put("outside", new string('b', 8000) + "\0" + suffix);
        repo.StageAll();
        var next = repo.Commit(Author, Actor, "after"u8);
        var patches = repo.Diff(first, next).ToArray();
        Assert.True(patches[0].IsBinary);
        Assert.Empty(patches[0].Hunks);
        Assert.False(patches[1].IsBinary);
        Assert.Equal(8001 + suffix.Length, patches[1].Hunks.Single().Lines.Last().Bytes.Length);
    }

    [Fact]
    public void UnstagedDiffVerifiesTheCapturedBytes()
    {
        var repo = Repository.Init(Root);
        Put("file", "abc");
        var paths = new WorktreePaths(repo);
        var reader = new WorktreeReader(repo, paths, [], default);
        Assert.Throws<IOException>(() => reader.Read("file", null, false, _ => "xyz"u8.ToArray()));
    }

    [Fact]
    public void PreservesLineBytesAndReportsIssuesOnlyOnAddedLines()
    {
        var repo = Repository.Init(Root);
        Put("text", "context \na\nb\nc\nd\ne\nlast");
        repo.StageAll();
        var first = repo.Commit(Author, Actor, "before"u8);
        Put("text", "context \n \tnew \nb\nc\nd\ne\nlast\n\n");
        var unstaged = Assert.Single(repo.DiffUnstaged(1));
        Assert.Equal(2, unstaged.Hunks.Count);
        Assert.Equal(3, unstaged.Additions);
        Assert.Equal(2, unstaged.Deletions);
        var lines = unstaged.Hunks.SelectMany(h => h.Lines).ToArray();
        Assert.Equal(GitWhitespaceIssue.None, lines[0].Issues);
        Assert.Equal(GitWhitespaceIssue.SpaceBeforeTab | GitWhitespaceIssue.TrailingWhitespace, lines[2].Issues);
        Assert.Equal(GitWhitespaceIssue.BlankAtEnd, lines[^1].Issues);
        Assert.Contains(lines, line => line.NewLine == null && line.Bytes.Span.SequenceEqual("last"u8));
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(unstaged.Change.After!.Value.Id));
        repo.StageAll();
        Assert.Equal(unstaged.Change, Assert.Single(repo.DiffStaged()).Change);
        var next = repo.Commit(Author, Actor, "next"u8);
        Assert.Equal(new GitDiffStat(1, 0, 3, 2), GitDiffStat.Summarize(repo.Diff(first, next)));
        Assert.Single(Assert.Single(repo.Diff(first, next)).Hunks);
        Assert.Empty(repo.Diff(next, next));
        Assert.Throws<OperationCanceledException>(() => repo.Diff(first, next, cancellationToken: new(true)).ToArray());
        var reverse = Assert.Single(repo.Diff(next, first, contextLines: 0));
        Assert.Equal((2, 1, 2, 1), Coordinates(reverse.Hunks[0]));
        Assert.Equal((0, 0, 1, 7), Coordinates(Assert.Single(Assert.Single(repo.Diff(null, first)).Hunks)));
    }

    private static (int, int, int, int) Coordinates(GitHunk h) => (h.OldStart, h.OldCount, h.NewStart, h.NewCount);

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task NumstatAndHunksMatchGitForMovesBinaryAndCrlfEdits(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        Put("a", "moved\n");
        Put("b", "binary\0old");
        Put("text", "one\ntwo\nthree\nfour\nfive\nsix\nseven\n");
        repo.StageAll();
        var first = repo.Commit(Author, Actor, "first"u8);
        repo.Move(new("a"), new("moved"));
        Put("b", "binary\0new");
        Put("text", "one\ntwo\r\nthree\nfour\nfive\nsix\n");
        var next = repo.Commit(Author, Actor, "second"u8, new() { IncludeTracked = true });
        var patches = repo.Diff(first, next, new() { Renames = GitRenameDetection.Exact }, 1).ToArray();
        var move = Assert.Single(patches, p => p.Change.Kind == GitChangeKind.Renamed);
        Assert.Empty(move.Hunks);
        Assert.Equal("a", move.Change.Before?.Path.ToString());
        var binary = Assert.Single(patches, p => p.IsBinary);
        Assert.Null(binary.Additions);
        Assert.Equal(new GitDiffStat(3, 1, 1, 2), GitDiffStat.Summarize(patches));
        var stat = Encoding.UTF8.GetString(await GitCli.RunAsync(Root, "diff", "--numstat", "-M100%", first.ToString(), next.ToString()));
        Assert.Contains("0\t0\ta => moved\n", stat);
        Assert.Contains("-\t-\tb\n", stat);
        Assert.Contains("1\t2\ttext\n", stat);
        var text = Assert.Single(patches, p => p.Change.Path.ToString() == "text");
        var diff = Encoding.UTF8.GetString(await GitCli.RunAsync(Root, "diff", "-U1", first.ToString(), next.ToString(), "--", "text"));
        foreach (var hunk in text.Hunks)
        {
            static string Range(int start, int count) => count == 1 ? start.ToString() : $"{start},{count}";
            Assert.Contains($"@@ -{Range(hunk.OldStart, hunk.OldCount)} +{Range(hunk.NewStart, hunk.NewCount)} @@", diff);
            string body = string.Concat(hunk.Lines.Select(l =>
                (l.OldLine == null ? "+" : l.NewLine == null ? "-" : " ") + Encoding.UTF8.GetString(l.Bytes.Span)));
            Assert.Contains(body, diff);
        }
    }

    [Fact]
    public void LargeUnstagedBinaryUsesTheSameProbeAsStagedContent()
    {
        var repo = Repository.Init(Root);
        repo.HardReset(Commit(repo, [], ("x", "text")), Actor);
        string file = Path.Combine(Root, "x");
        using (var stream = File.Create(file)) stream.SetLength(TextLines.Limit + 1);
        var patch = Assert.Single(repo.DiffUnstaged());
        Assert.True(patch.IsBinary);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(patch.Change.After!.Value.Id));
        repo.StageAll();
        Assert.True(Assert.Single(repo.DiffStaged()).IsBinary);
        using (var stream = File.OpenWrite(file)) stream.Write(Enumerable.Repeat((byte)'x', TextLines.BinaryProbe).ToArray());
        Assert.Throws<NotSupportedException>(() => repo.DiffUnstaged().ToArray());
    }

    [Fact]
    public void IgnoringCrPreservesBinaryDeletionsEmbeddedCrAndMissingNewlines()
    {
        var repo = Repository.Init(Root);
        repo.HardReset(Commit(repo, [], (".gitattributes", "*.dat -text\n"), ("text.dat", "a\nb\n"),
            ("blob.dat", "a\0\n"), ("embedded.dat", "ab\n"), ("end.dat", "z\n"), ("gone.dat", ""),
            ("staged.dat", "old\n")), Actor);
        Put("text.dat", "a\r\nb\r\n");
        Put("blob.dat", "a\0\r\n");
        Put("embedded.dat", "a\rb\n");
        Put("end.dat", "z");
        Put("staged.dat", "new\n");
        repo.Stage(new("staged.dat"));
        Put("untracked.dat", "other");
        File.Delete(Path.Combine(Root, "gone.dat"));
        Assert.Equal(5, repo.CompareUnstaged().Count);
        var changes = repo.CompareUnstaged(ignoreCrAtEol: true);
        Assert.Equal(["blob.dat", "embedded.dat", "end.dat", "gone.dat"], changes.Select(c => c.Path.ToString()));
        var patches = repo.DiffUnstaged(ignoreCrAtEol: true).ToArray();
        Assert.Equal(changes, patches.Select(p => p.Change));
        Assert.True(patches[0].IsBinary);
        Assert.Throws<OperationCanceledException>(() => repo.CompareUnstaged(true, new(true)));
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task UnstagedCrAtEolMatchesGitWithoutRewritingPatchBytes(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        repo.HardReset(Commit(repo, [], (".gitattributes", "*.dat -text\n"), ("x.dat", "a\nb\n")), Actor);
        Put("x.dat", "a\r\nb\r\n");
        Assert.Empty(await GitCli.RunAsync(Root, "diff", "--ignore-cr-at-eol", "--exit-code"));
        Assert.Empty(repo.CompareUnstaged(ignoreCrAtEol: true));
        Assert.Empty(repo.DiffUnstaged(ignoreCrAtEol: true));
        if (!OperatingSystem.IsWindows())
        {
            string path = Path.Combine(Root, "x.dat");
            File.SetUnixFileMode(path, File.GetUnixFileMode(path) | UnixFileMode.UserExecute);
            Assert.Single(repo.CompareUnstaged(ignoreCrAtEol: true));
            Assert.Empty(Assert.Single(repo.DiffUnstaged(ignoreCrAtEol: true)).Hunks);
        }
        Put("x.dat", "a\r\nnew\r\n");
        string stat = Encoding.UTF8.GetString(await GitCli.RunAsync(Root, "diff", "--ignore-cr-at-eol", "--numstat"));
        Assert.Equal("1\t1\tx.dat\n", stat);
        var patch = Assert.Single(repo.DiffUnstaged(ignoreCrAtEol: true));
        Assert.Equal(1, patch.Additions);
        Assert.Equal(1, patch.Deletions);
        Assert.Equal("new\r\n", Encoding.UTF8.GetString(Assert.Single(patch.Hunks).Lines.Last().Bytes.Span));
    }

    [GitTheory]
    [InlineData("z\n", "z", false)]
    [InlineData("z", "z\n", false)]
    [InlineData("z\r\n", "z", false)]
    [InlineData("a\nb\n", "a\nb", false)]
    [InlineData("", "\n", true)]
    public async Task IgnoringCrStillReportsFinalNewlineChanges(string before, string after, bool gitReportsChange)
    {
        var repo = Repository.Init(Root);
        repo.HardReset(Commit(repo, [], (".gitattributes", "*.dat -text\n"), ("x.dat", before)), Actor);
        Put("x.dat", after);
        var stat = await GitCli.RunAsync(Root, "diff", "--ignore-cr-at-eol", "--numstat");
        Assert.Equal(gitReportsChange ? "1\t0\tx.dat\n" : "", Encoding.UTF8.GetString(stat));
        if (!gitReportsChange)
            Assert.Empty(await GitCli.RunAsync(Root, "diff", "--ignore-cr-at-eol", "--exit-code"));
        Assert.Single(repo.CompareUnstaged(ignoreCrAtEol: true));
        Assert.Single(Assert.Single(repo.DiffUnstaged(ignoreCrAtEol: true)).Hunks);
    }
}
