using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.AuthorTests;

namespace Lokad.Git.Tests;

public sealed class TreeMergeTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-merge-");
    private string Root => _root.FullName;
    public void Dispose() => _root.Delete(true);

    internal static ObjectId Commit(Repository repo, ObjectId[] parents, params (string Name, string Data)[] files)
    {
        var entries = files.Select(f => new GitTreeEntry(new GitPath(f.Name), GitFileMode.Regular,
            repo.WriteObject(GitObjectKind.Blob, Encoding.UTF8.GetBytes(f.Data)))).ToArray();
        return repo.WriteCommit(repo.WriteTree(entries), parents, Author, Actor, "subject\n"u8);
    }

    [Theory]
    [InlineData("a\nb\nc\n", "A\nb\nc\n", "a\nb\nC\n", "A\nb\nC\n", false)]
    [InlineData("a\nb\nc\n", "b\nc\n", "a\nb\nC\n", "b\nC\n", false)]
    [InlineData("a\nb\nc\n", "one\na\nb\nc\n", "a\nb\nc\ntwo", "one\na\nb\nc\ntwo", false)]
    [InlineData("a\nb\nc\n", "x\nb\nc\n", "x\nb\ny\n", "x\nb\ny\n", false)]
    [InlineData("a\nb\nc", "a\nL\nc", "a\nR\nc", "a\n<<<<<<< HEAD\nL\n=======\nR\n>>>>>>> incoming\nc", true)]
    [InlineData("a\nb\nc", "a\nc", "a\nR\nc", "a\n<<<<<<< HEAD\n=======\nR\n>>>>>>> incoming\nc", true)]
    public void MergesLineIntervalsAndMarksOverlaps(string basis, string a, string b, string expected, bool conflict)
    {
        var result = TextMerge.Combine(Encoding.UTF8.GetBytes(basis), Encoding.UTF8.GetBytes(a),
            Encoding.UTF8.GetBytes(b), default);
        Assert.Equal(expected, Encoding.UTF8.GetString(result.Bytes));
        Assert.Equal(conflict, result.Conflict);
    }

    [Fact]
    public void ConflictsKeepBinaryDeleteAndDirectoryFileStages()
    {
        var repo = Repository.Init(Root);
        var basis = Commit(repo, [], ("bin", "a\0"), ("delete", "original"));
        var ours = Commit(repo, [basis], ("bin", "b\0"), ("name", "flat"));
        var theirs = Commit(repo, [basis], ("bin", "c\0"), ("delete", "updated"), ("name/child", "nested"));
        var result = repo.CombineHeads(ours, theirs, Actor, default);
        Assert.Equal([GitConflictKind.Binary, GitConflictKind.ModifyDelete, GitConflictKind.DirectoryFile],
            result.Conflicts.Select(e => e.Kind));
        Assert.Equal([1, 2, 3, 1, 3, 0, 2], result.Index.Select(e => e.Stage));
        Assert.Equal(["bin", "delete", "name/child", "name~HEAD"], result.Files.Select(e => e.Path.ToString()));
        Assert.Equal(repo.FindEntry(ours, new("bin")), result.Files[0]);
    }

    [Fact]
    public void RenameDeleteAndRenameRenameNeverLoseEitherSide()
    {
        var repo = Repository.Init(Root);
        var basis = Commit(repo, [], ("x", "original"));
        var ours = Commit(repo, [basis], ("y", "original"));
        var other = Commit(repo, [basis], ("z", "original"));
        var deleted = Commit(repo, [basis]);
        var conflict = repo.CombineHeads(ours, other, Actor, default);
        Assert.Equal([1, 2, 3], conflict.Index.Select(e => e.Stage));
        Assert.Equal(["x", "y", "z"], conflict.Index.Select(e => e.Path.ToString()));
        Assert.All(conflict.Conflicts, c => Assert.Equal(GitConflictKind.Rename, c.Kind));
        var remove = repo.CombineHeads(ours, deleted, Actor, default);
        Assert.Equal([1, 2], remove.Index.Select(e => e.Stage));
        Assert.Equal("y", Assert.Single(remove.Files).Path.ToString());
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task CleanContentRenameAndCrissCrossTreesMatchGit(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        var root = Commit(repo, [], ("a", "1\n2\n3\n"), ("old", "original"));
        var left = Commit(repo, [root], ("a", "A\n2\n3\n"), ("new", "original"));
        var right = Commit(repo, [root], ("a", "1\n2\nC\n"), ("old", "edited"));
        await Verify(left, right);
        var first = Commit(repo, [left, right], ("a", "A\n2\nC\n"), ("new", "edited"), ("left", "ours"));
        var second = Commit(repo, [right, left], ("a", "A\nsecond\nC\n"), ("new", "edited"));
        Assert.Equal(2, repo.MergeBases(first, second).Count);
        await Verify(first, second);

        async Task Verify(ObjectId a, ObjectId b)
        {
            var result = repo.CombineHeads(a, b, Actor, default);
            Assert.Empty(result.Conflicts);
            var expected = await GitCli.RunAsync(Root, "merge-tree", "--write-tree", a.ToString(), b.ToString());
            Assert.Equal(Encoding.ASCII.GetString(expected).Trim(), repo.WriteTree(result.Files).ToString());
        }
    }
}
