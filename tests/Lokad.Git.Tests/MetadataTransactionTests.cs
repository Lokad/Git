namespace Lokad.Git.Tests;

public sealed class MetadataTransactionTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-ref-files-");
    private string PathFor(string name) => Path.Combine(_root.FullName, name);
    public void Dispose() => _root.Delete(recursive: true);

    [Theory]
    [InlineData("Lock", 2)]
    [InlineData("Write", 3)]
    [InlineData("Publish", 1)]
    [InlineData("Publish", 2)]
    [InlineData("Publish", 3)]
    [InlineData("Publish", 4)]
    public void FaultsRestoreReplacementsDeletionsAndCreations(string operation, int step)
    {
        File.WriteAllText(PathFor("a"), "before");
        File.WriteAllText(PathFor("b"), "delete");
        File.WriteAllText(PathFor("unrelated.lock"), "foreign");
        int seen = 0;
        var error = Assert.Throws<IOException>(() =>
        {
            using var transaction = new MetadataTransaction((op, _) =>
            {
                if (op.ToString() == operation && ++seen == step) throw new IOException("injected");
            });
            foreach (var name in new[] { "a", "b", "c", "d" }) transaction.Reserve(PathFor(name));
            transaction.Stage(PathFor("a"), stream => stream.Write("after"u8), default);
            transaction.Stage(PathFor("b"), null, default);
            transaction.Stage(PathFor("c"), stream => stream.Write("new"u8), default);
            transaction.Stage(PathFor("d"), stream => stream.Write("last"u8), default);
            transaction.Publish(default);
        });
        Assert.Equal("injected", error.Message);
        Assert.Equal("before", File.ReadAllText(PathFor("a")));
        Assert.Equal("delete", File.ReadAllText(PathFor("b")));
        Assert.Equal("foreign", File.ReadAllText(PathFor("unrelated.lock")));
        Assert.Equal(3, _root.GetFiles().Length);
    }

    [Fact]
    public void PartialWritesAndCancellationBeforePublicationLeaveNoStagingFiles()
    {
        var path = PathFor("destination");
        using (var files = new MetadataTransaction())
        {
            files.Reserve(path);
            Assert.Throws<IOException>(() => files.Stage(path, stream =>
            {
                stream.Write("some"u8);
                throw new IOException("disk full");
            }, default));
        }
        Assert.Empty(_root.GetFiles());
        using (var files = new MetadataTransaction())
        {
            files.Reserve(path);
            files.Stage(path, stream => stream.Write("all"u8), default);
            Assert.Throws<OperationCanceledException>(() => files.Publish(new CancellationToken(true)));
        }
        Assert.Empty(_root.GetFiles());
    }

    [Fact]
    public void LocksStayHeldThroughTheLastRenameAndLateCancellationDoesNotSplitTheBatch()
    {
        using var cts = new CancellationTokenSource();
        var a = PathFor("a");
        var b = PathFor("b");
        using (var files = new MetadataTransaction((op, path) =>
        {
            if (op != MetadataWriteStep.Publish) return;
            cts.Cancel();
            if (path == b) Assert.Throws<GitLockException>(() => new GitLockFile(a));
        }))
        {
            files.Reserve(a);
            files.Reserve(b);
            files.Stage(a, stream => stream.Write("first"u8), cts.Token);
            files.Stage(b, stream => stream.Write("second"u8), cts.Token);
            files.Publish(cts.Token);
        }
        Assert.Equal("first", File.ReadAllText(a));
        Assert.Equal("second", File.ReadAllText(b));
        Assert.Equal(2, _root.GetFiles().Length);
    }
}
