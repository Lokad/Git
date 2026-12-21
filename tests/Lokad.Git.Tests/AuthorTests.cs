using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class AuthorTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-author-");
    private string Root => _root.FullName;
    private string At(string name) => Path.Combine(Root, name);
    private void Put(string name, string text) => File.WriteAllText(At(name), text);
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void InitialTrackedAndAmendedCommitsPreserveStagedBytesAndIgnoreUntrackedFiles(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        Assert.Throws<InvalidOperationException>(() => repo.Commit(Author, Actor, "none"u8, new() { Amend = true }));
        Assert.Throws<InvalidOperationException>(() => repo.Commit(Author, Actor, "none"u8));
        Put("tracked", "a");
        repo.StageAll();
        Put("tracked", "b");
        Put("untracked", "c");
        var first = repo.Commit(Author, Actor, "first\n"u8);
        Assert.Equal("a", repo.ReadText(first, new("tracked")));
        Assert.Equal(first, repo.Resolve("main"));
        Assert.Empty(repo.ReadCommit(first).Parents);
        Assert.Throws<InvalidOperationException>(() => repo.Commit(Author, Actor, "empty"u8));
        var second = repo.Commit(Author, Actor, "second\n"u8, new() { IncludeTracked = true });
        Assert.Equal("b", repo.ReadText(second, new("tracked")));
        Assert.True(Assert.Single(repo.Status()).Untracked);
        Assert.Null(repo.FindEntry(second, new("untracked")));
        byte[] raw = Encoding.Latin1.GetBytes("résumé\n\nx\r\nfin");
        var amended = repo.Commit(Author, Actor, raw, new() { Amend = true, EncodingName = "ISO-8859-1" });
        var actual = repo.ReadCommit(amended);
        Assert.Equal("ISO-8859-1", actual.EncodingName);
        Assert.Equal(raw, actual.RawMessage.ToArray());
        Assert.Equal(first, Assert.Single(actual.Parents));
        Assert.Equal(Author.When.Offset, actual.Author.When.Offset);
        Assert.Equal(Actor.When.Offset, actual.Committer.When.Offset);
        Assert.Equal(amended, repo.ResolveCommit("HEAD"));
        Assert.Contains($"{second} {amended}", File.ReadAllText(At(".git/logs/HEAD")));
        repo.Checkout(first.ToString(), Actor);
        var detached = repo.Commit(Author, Actor, "detached"u8, new() { AllowEmpty = true });
        Assert.Equal(first, Assert.Single(repo.ReadCommit(detached).Parents));
        Assert.Equal(amended, repo.Resolve("main"));
        Assert.Null(repo.FindReference("HEAD")?.SymbolicTarget);
    }

    [Fact]
    public void InvalidInputAndFailedRefUpdatesPreserveTheIndexAndHead()
    {
        var repo = Repository.Init(Root);
        Put("a", "initial");
        repo.StageAll();
        byte[] before = File.ReadAllBytes(At(".git/index"));
        Put("a", "changed");
        var options = new GitCommitOptions { IncludeTracked = true };
        Assert.Throws<ArgumentException>(() => repo.Commit(Author with { Name = "A\nparent bad" }, Actor, "x"u8, options));
        Assert.Throws<ArgumentException>(() => repo.Commit(Author, Actor, "x\0"u8));
        Assert.Throws<ArgumentException>(() => repo.Commit(Author, Actor, "x"u8, new() { EncodingName = "test\n" }));
        Put(".git/refs/heads/main.lock", "busy");
        Assert.Throws<GitLockException>(() => repo.Commit(Author, Actor, "x"u8, options));
        Assert.Null(repo.FindReference("HEAD")?.Id);
        Assert.Equal(before, File.ReadAllBytes(At(".git/index")));
        Assert.False(File.Exists(At(".git/index.lock")));
        Assert.Equal("changed", File.ReadAllText(At("a")));
    }

    [Fact]
    public void MissingStagedBlobPreventsStandaloneTreeAndCommitPublication()
    {
        var repo = Repository.Init(Root);
        Put("file", "staged");
        repo.StageAll();
        var entry = Assert.Single(repo.ReadIndex()).File;
        var tree = repo.WriteIndexTree();
        var id = entry.Id.ToString();
        File.Delete(At($".git/objects/{id[..2]}/{id[2..]}"));
        Assert.Throws<GitObjectNotFoundException>(() => repo.WriteTree([entry]));
        Assert.Throws<GitObjectNotFoundException>(() => repo.WriteIndexTree());
        Assert.Throws<GitObjectNotFoundException>(() => repo.Commit(Author, Actor, "missing"u8));
        Assert.Null(repo.FindReference("HEAD")?.Id);
        Assert.Equal(entry, Assert.Single(repo.ReadIndex()).File);
        Assert.Equal(entry.Id, repo.WriteObject(GitObjectKind.Blob, "staged"u8));
        Assert.Equal(tree, repo.WriteIndexTree());
    }

    [Fact]
    public void IdenticalAmendVerifiesTheSnapshotWithoutLoggingAChange()
    {
        var repo = Repository.Init(Root);
        Put("file", "staged");
        repo.StageAll();
        var tip = repo.Commit(Author, Actor, "first"u8);
        var log = File.ReadAllText(At(".git/logs/HEAD"));
        var blob = Assert.Single(repo.ReadIndex()).File.Id;
        var id = blob.ToString();
        File.Delete(At($".git/objects/{id[..2]}/{id[2..]}"));
        var full = Repository.Open(Root, new() { FullVerification = true });
        Assert.Equal(blob, Assert.Throws<GitObjectNotFoundException>(() => Amend(repo)).Id);
        Assert.Equal(blob, Assert.Throws<GitObjectNotFoundException>(() => Amend(full)).Id);
        repo.WriteObject(GitObjectKind.Blob, "staged"u8);
        Assert.Equal(tip, Amend(repo));
        Assert.Equal(log, File.ReadAllText(At(".git/logs/HEAD")));

        static ObjectId Amend(Repository repo) => repo.Commit(Author, Actor, "first"u8, new() { Amend = true });
    }

    [Fact]
    public void OnlyFullVerificationRequiresBlobsFromPreviousSnapshots()
    {
        var repo = Repository.Init(Root);
        Put("file", "old");
        repo.StageAll();
        var first = repo.Commit(Author, Actor, "first"u8);
        var id = Assert.Single(repo.ReadIndex()).File.Id.ToString();
        Put("file", "new");
        repo.StageAll();
        File.Delete(At($".git/objects/{id[..2]}/{id[2..]}"));
        var full = Repository.Open(Root, new() { FullVerification = true });
        var error = Assert.Throws<GitObjectNotFoundException>(() => full.Commit(Author, Actor, "next"u8));
        Assert.Equal(id, error.Id.ToString());
        Assert.Equal(first, repo.Resolve("HEAD"));
        var next = repo.Commit(Author, Actor, "next"u8);
        Assert.Equal("new", repo.ReadText(next, new GitPath("file")));
    }

    [Fact]
    public void TreeOrderingPreservesRawBytesAndRejectsDirectoryOverlap()
    {
        var repo = Repository.Init(Root, new() { Bare = true });
        var id = repo.WriteObject(GitObjectKind.Blob, "test"u8);
        GitTreeEntry entry = new(new("a"), GitFileMode.Regular, id);
        GitTreeEntry child = new(new("a/b"), GitFileMode.Executable, id);
        Assert.Throws<ArgumentException>(() => repo.WriteTree([entry, child]));
        Assert.Throws<ArgumentException>(() => repo.WriteTree([entry, entry]));
        GitTreeEntry raw = new(new GitPath([255]), GitFileMode.Regular, id);
        var tree = repo.WriteTree([raw, child, entry with { Path = new("a.b") }]);
        var files = repo.ReadTree(tree);
        Assert.Equal("a.b", files[0].Path.ToString());
        Assert.Equal(GitFileMode.Directory, files[1].Mode);
        Assert.Equal(raw, files[2]);
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task WritesByteIdenticalTreesAndOrderedMergeCommits(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        Directory.CreateDirectory(At("dir/sub"));
        Put("dir/sub/text", "base");
        Put("dir.a", "another");
        Put("dir0", "third");
        await GitCli.RunAsync(Root, "add", "-A");
        string tree = Encoding.ASCII.GetString(await GitCli.RunAsync(Root, "write-tree")).Trim();
        Assert.Equal(tree, repo.WriteIndexTree().ToString());
        var first = repo.Commit(Author, Actor, "initial\n"u8);
        Put("dir/sub/text", "changed");
        var left = repo.Commit(Author, Actor, "left\n"u8, new() { IncludeTracked = true });
        var right = repo.WriteCommit(ObjectId.Parse(tree), [first], Author, Actor, "right"u8);
        string body = $"tree {tree}\nparent {right}\nparent {left}\nauthor A. Writer <writer@example.org> 1700001100 -0330\n" +
            "committer C. Editor <editor@example.org> 1700001500 +0545\nencoding ISO-8859-1\n\nrésumé\n\nbody";
        byte[] payload = Encoding.Latin1.GetBytes(body);
        var expected = await GitCli.RunWithInputAsync(Root, payload, "hash-object", "-t", "commit", "--stdin");
        var merged = repo.WriteCommit(ObjectId.Parse(tree), [right, left], Author, Actor,
            Encoding.Latin1.GetBytes("résumé\n\nbody"), "ISO-8859-1");
        Assert.Equal(Encoding.ASCII.GetString(expected).Trim(), merged.ToString());
        Assert.Equal(left, repo.ResolveCommit("HEAD"));
        repo.HardReset(merged, Actor);
        Assert.Equal(payload, await GitCli.RunAsync(Root, "cat-file", "commit", "HEAD"));
        Assert.Equal([right, left], repo.ReadCommit(merged).Parents);
        Assert.Empty(await GitCli.RunAsync(Root, "status", "--porcelain"));
        await GitCli.RunAsync(Root, "fsck", "--strict");
    }
}
