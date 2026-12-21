using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class RepackTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-maintenance-");
    private string Root => _root.FullName;
    private string At(string name) => Path.Combine(Root, name);
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void OnlyExplicitPruningDropsUnreachableObjectsAndKeepsIndexAndReflogRoots(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        var tip = Commit(repo, [], ("a", "initial"));
        var prior = Commit(repo, [tip], ("a", "reflog only"));
        repo.HardReset(prior, Actor);
        repo.HardReset(tip, Actor);
        repo.HardReset(tip, Actor);
        Assert.Equal(tip, repo.Resolve("ORIG_HEAD"));
        File.WriteAllText(At("index"), "staged only");
        repo.StageAll();
        var staged = repo.ReadIndex().Single(e => e.Path.ToString() == "index").File.Id;
        var orphan = Commit(repo, [], ("orphan", "prune"));
        repo.ReadCommit(orphan);
        Assert.Equal(0, repo.Repack().PrunedObjects);
        Assert.Equal(orphan, Repository.Open(Root).ReadCommit(orphan).Id);
        Assert.Equal(0, repo.Repack().RetiredPacks);
        var result = repo.Repack(pruneUnreachable: true);
        Assert.Equal(3, result.PrunedObjects);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadCommit(orphan));
        var fresh = Repository.Open(Root);
        Assert.Throws<GitObjectNotFoundException>(() => fresh.ReadObject(orphan));
        Assert.Equal("reflog only", fresh.ReadText(prior, new("a")));
        using var blob = fresh.OpenBlob(staged);
        Assert.Equal(11, blob.Length);
        Assert.Equal(tip, fresh.Resolve("HEAD"));
        Assert.Single(Directory.GetFiles(At(".git/objects/pack"), "*.pack"));
        Assert.Empty(Directory.GetDirectories(At(".git/objects"), "incoming-*"));
    }

    [Fact]
    public void RepackRetiresReadOnlyObjectFiles()
    {
        var repo = Repository.Init(Root);
        var blob = repo.WriteObject(GitObjectKind.Blob, "initial"u8);
        string id = blob.ToString();
        string path = At($".git/objects/{id[..2]}/{id[2..]}");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        repo.Repack();
        Assert.False(File.Exists(path));
        var files = Directory.GetFiles(At(".git/objects/pack"));
        foreach (var file in files) File.SetAttributes(file, FileAttributes.ReadOnly);
        repo.WriteObject(GitObjectKind.Blob, "additional"u8);
        Assert.Equal(1, repo.Repack().RetiredPacks);
        Assert.All(files, file => Assert.False(File.Exists(file)));
        using var content = Repository.Open(Root).OpenBlob(blob);
        Assert.Equal(7, content.Length);
    }

    [Fact]
    public void RechecksPreciousObjectsBeforeRetiringStorage()
    {
        var repo = Repository.Init(Root);
        var blob = repo.WriteObject(GitObjectKind.Blob, "loose"u8).ToString();
        File.AppendAllText(At(".git/config"), "[extensions]\npreciousObjects = true\n");
        Assert.Throws<NotSupportedException>(() => repo.Repack());
        Assert.Throws<NotSupportedException>(() => repo.Repack(true));
        Assert.True(File.Exists(At($".git/objects/{blob[..2]}/{blob[2..]}")));
        Assert.Empty(Directory.GetFiles(At(".git/objects/pack")));
    }

    [Fact]
    public void DamagedIndexLocksCorruptReflogAndCancellationPreventDestructiveRetirement()
    {
        var repo = Repository.Init(Root);
        var tip = Commit(repo, [], ("a", "tracked"));
        repo.HardReset(tip, Actor);
        var orphan = repo.WriteObject(GitObjectKind.Blob, "loose"u8);
        var hex = orphan.ToString();
        string path = At($".git/objects/{hex[..2]}/{hex[2..]}");
        using var stop = new CancellationTokenSource();
        Assert.Throws<OperationCanceledException>(() => repo.Consolidate(false, stop.Token, stop.Cancel));
        Assert.True(File.Exists(path));
        Assert.Equal(tip, repo.Resolve("HEAD"));
        Assert.Empty(Directory.GetDirectories(At(".git/objects"), "incoming-*"));
        File.WriteAllText(At(".git/index.lock"), "busy");
        Assert.Throws<GitLockException>(() => repo.Repack(true));
        Assert.Equal("busy", File.ReadAllText(At(".git/index.lock")));
        File.Delete(At(".git/index.lock"));
        string index = At(".git/index");
        byte[] before = File.ReadAllBytes(index);
        File.WriteAllText(index, "damage");
        Assert.Throws<InvalidDataException>(() => repo.Repack(true));
        File.WriteAllBytes(index, before);
        File.AppendAllText(At(".git/logs/HEAD"), "invalid\n");
        Assert.Throws<InvalidDataException>(() => repo.Repack(true));
        Assert.True(File.Exists(path));
        Assert.False(File.Exists(At(".git/lokad-repack.lock")));
        Assert.False(File.Exists(At(".git/packed-refs.lock")));
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task KeepsCachedTreesAndResolveUndoObjects(GitObjectFormat format)
    {
        var repo = Repository.Init(Root, new() { Format = format });
        var a = repo.WriteObject(GitObjectKind.Blob, "left"u8);
        var b = repo.WriteObject(GitObjectKind.Blob, "right"u8);
        byte[] stages = System.Text.Encoding.ASCII.GetBytes($"100644 {a} 2\tf\n100644 {b} 3\tf\n");
        await GitCli.RunWithInputAsync(Root, stages, "update-index", "--index-info");
        File.WriteAllText(At("f"), "resolved");
        await GitCli.RunAsync(Root, "add", "f");
        var tree = ObjectId.Parse(System.Text.Encoding.ASCII.GetString(await GitCli.RunAsync(Root, "write-tree")).Trim());
        Assert.NotEmpty(await GitCli.RunAsync(Root, "ls-files", "--resolve-undo"));
        Assert.Equal(0, repo.Repack(true).PrunedObjects);
        using var left = repo.OpenBlob(a);
        using var right = repo.OpenBlob(b);
        Assert.Single(repo.ReadTree(tree));
        await GitCli.RunAsync(Root, "fsck", "--strict");
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task ProtectsDetachedLinkedHeadsAndUncommittedGitIndexEntries(GitObjectFormat format)
    {
        var repo = Repository.Init(At("work"), new() { Format = format });
        var tip = Commit(repo, [], ("a", "initial"));
        repo.HardReset(tip, Actor);
        var linked = Commit(repo, [tip], ("a", "detached"));
        await GitCli.RunAsync(At("work"), "worktree", "add", "--detach", At("linked"), linked.ToString());
        File.WriteAllText(At("linked/pending"), "index only");
        await GitCli.RunAsync(At("linked"), "add", "pending");
        var other = Repository.Open(At("linked"));
        var staged = other.ReadIndex().Single(e => e.Path.ToString() == "pending").File.Id;
        await GitCli.RunAsync(At("work"), "repack", "-ad");
        var garbage = Commit(repo, [], ("x", "discard"));
        var result = repo.Repack(pruneUnreachable: true);
        Assert.Equal(3, result.PrunedObjects);
        Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(garbage));
        Assert.Equal("detached", other.ReadText(linked, new("a")));
        using var file = Repository.Open(At("linked")).OpenBlob(staged);
        Assert.Equal(10, file.Length);
        Assert.Equal("A  pending\n", System.Text.Encoding.UTF8.GetString(await GitCli.RunAsync(At("linked"), "status", "--porcelain")));
        await GitCli.RunAsync(At("work"), "fsck", "--strict");
        await GitCli.RunAsync(At("linked"), "fsck", "--strict");
        string index = Assert.Single(Directory.GetFiles(At("work/.git/objects/pack"), "*.idx"));
        await GitCli.RunAsync(At("work"), "verify-pack", index);
    }
}
