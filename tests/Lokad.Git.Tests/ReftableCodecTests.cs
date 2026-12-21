using System.Text;
using Lokad.Git.Fixtures;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Lokad.Git.Tests;

public sealed class ReftableCodecTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-reftable-");
    private string Root => _root.FullName;
    public void Dispose() => _root.DeleteFixture();

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void ReadsIncrementalAndCompactedRecordsAndRejectsDamage(GitObjectFormat format)
    {
        var table = new Reftable(format, true);
        var id = new ObjectId(Enumerable.Repeat((byte)1, format.ByteLength()).ToArray());
        var first = new Reftable.Batch();
        first.Refs["HEAD"] = new("HEAD", null, "refs/heads/main");
        first.Refs["refs/heads/main"] = new("refs/heads/main", id);
        first.Logs[new("HEAD", 1)] = Reftable.Entry(null, id, TestCommits.Actor, "initial");
        for (int i = 0; i < 2048; i++)
        {
            string key = $"refs/tags/été-{i:D4}";
            first.Refs[key] = new(key, id, null, id);
        }
        byte[] bytes = Write(first);
        AssertIndex(bytes, 44);
        Assert.Equal(0UL, ReadUInt64BigEndian(bytes.AsSpan(^12)));
        table.Add(bytes, default);
        Assert.Equal(2050, table.Refs.Count);
        Assert.Equal(id, table.Refs["refs/tags/été-1337"].PeeledId);
        Assert.Equal(id, Assert.Single(table.Logs).Value.New);
        var remove = new Reftable.Batch();
        remove.Refs["refs/heads/main"] = null;
        remove.Logs[new("HEAD", 1)] = null;
        table.Add(Write(remove), default);
        Assert.Empty(table.Logs);
        Assert.DoesNotContain("refs/heads/main", table.Refs.Keys);
        var logs = new Reftable.Batch();
        logs.Logs[new("HEAD", 3)] = Reftable.Entry(id, null, TestCommits.Actor, "détaché");
        table.Add(Write(logs), default);
        Assert.Equal(id, Assert.Single(table.Logs).Value.Old);
        var fresh = new Reftable(format, true);
        fresh.Add(Write(new(), compact: true), default);
        Assert.Equal(2049, fresh.Refs.Count);
        Assert.Equal(4UL, fresh.Max);
        Assert.Equal(1UL, fresh.Indexes["HEAD"]);
        Assert.Null(Assert.Single(fresh.Logs).Value.New);
        foreach (int i in new[] { 0, 4, 20, format == GitObjectFormat.Sha1 ? 28 : 32, bytes.Length - 1 })
        {
            bytes[i] ^= 1;
            Assert.Throws<InvalidDataException>(() => new Reftable(format, true).Add(bytes, default));
            bytes[i] ^= 1;
        }
        Assert.Throws<InvalidDataException>(() => new Reftable(format, false).Add(bytes[..^1], default));

        byte[] Write(Reftable.Batch batch, bool compact = false)
        {
            using var output = new MemoryStream();
            table.Write(output, batch, compact, default);
            return output.ToArray();
        }
    }

    private static void AssertIndex(byte[] bytes, int footerOffset)
    {
        int position = checked((int)ReadUInt64BigEndian(bytes.AsSpan(^footerOffset)));
        Assert.InRange(position, 24, bytes.Length - 68);
        Assert.Equal((byte)'i', bytes[position]);
    }

    [Fact]
    public void LogOnlyTableSpansMoreThanOneMaximumSizeBlock()
    {
        var table = new Reftable(GitObjectFormat.Sha1, true);
        var batch = new Reftable.Batch();
        var id = ObjectId.Parse(new string('1', 40));
        var entry = Reftable.Entry(null, id, TestCommits.Actor, new string('x', 64 * 1024));
        for (int i = 0; i < 256; i++)
            batch.Logs[new($"refs/heads/log-{i:D4}", 1)] = entry;
        using var output = new MemoryStream();
        table.Write(output, batch, false, default);
        var bytes = output.ToArray();
        Assert.Equal((byte)'g', bytes[24]);
        Assert.Equal(0UL, ReadUInt64BigEndian(bytes.AsSpan(^20)));
        AssertIndex(bytes, 12);
        table.Add(bytes, default);
        Assert.Equal(batch.Logs.Count, table.Logs.Count);
        Assert.All(table.Logs.Values, v => Assert.True(entry.Detail.AsSpan().SequenceEqual(v.Detail)));
    }

    [GitTheory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public async Task ReadsIndexedRefsAndCompressedLogBlocksFromGit(GitObjectFormat format)
    {
        await GitCli.RunAsync(Root, "init", "-b", "main", "--ref-format=reftable", $"--object-format={format.ToString().ToLowerInvariant()}");
        await GitCli.RunAsync(Root, "config", "user.name", "An author");
        await GitCli.RunAsync(Root, "config", "user.email", "author@example.org");
        await GitCli.RunAsync(Root, "commit", "--allow-empty", "-m", "first");
        string head = Encoding.ASCII.GetString(await GitCli.RunAsync(Root, "rev-parse", "HEAD")).Trim();
        var input = string.Concat(Enumerable.Range(0, 2048).Select(i => $"create refs/heads/test-{i:D4} {head}\n"));
        await GitCli.RunWithInputAsync(Root, Encoding.ASCII.GetBytes(input), "update-ref", "--stdin", "-m", "batch");
        await GitCli.RunAsync(Root, "tag", "-am", "release", "v1");
        await GitCli.RunAsync(Root, "pack-refs", "--all");
        await GitCli.RunAsync(Root, "branch", "-D", "test-0300");

        string table = Path.Combine(Root, ".git/reftable");
        var data = new Reftable(format, true);
        foreach (var name in File.ReadLines(Path.Combine(table, "tables.list")))
            data.Add(File.ReadAllBytes(Path.Combine(table, name)), default);
        Assert.Equal(2050, data.Refs.Count);
        Assert.Equal(head, data.Refs["refs/heads/test-2047"].Id.ToString());
        Assert.Equal(head, data.Refs["refs/tags/v1"].PeeledId.ToString());
        Assert.Equal("refs/heads/main", data.Refs["HEAD"].SymbolicTarget);
        Assert.DoesNotContain("refs/heads/test-0300", data.Refs.Keys);
        Assert.DoesNotContain(data.Logs.Keys, k => k.Name == "refs/heads/test-0300");
        Assert.Equal(2049, data.Logs.Count);
        Assert.All(data.Logs.Values, v => Assert.Equal(head, v.New.ToString()));

        // Replace the stack with one independently encoded snapshot.
        string file = $"0x{data.Min:x12}-0x{data.Max + 1:x12}-12345678.ref";
        using (var output = File.Create(Path.Combine(table, file)))
            data.Write(output, new(), true, default);
        var snapshot = File.ReadAllBytes(Path.Combine(table, file));
        AssertIndex(snapshot, 44);
        AssertIndex(snapshot, 12);
        File.WriteAllText(Path.Combine(table, "tables.list"), file + "\n");
        await GitCli.RunAsync(Root, "refs", "verify");
        var refs = Encoding.UTF8.GetString(await GitCli.RunAsync(Root, "for-each-ref", "--format=%(refname)"));
        Assert.Equal(2049, refs.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
        foreach (string branch in new[] { "test-0000", "test-1024", "test-2047" })
        {
            var actual = await GitCli.RunAsync(Root, "rev-parse", "--verify", "refs/heads/" + branch);
            Assert.Equal(head, Encoding.ASCII.GetString(actual).Trim());
            var log = await GitCli.RunAsync(Root, "reflog", "show", branch, "--format=%gs");
            Assert.Equal("batch", Encoding.UTF8.GetString(log).Trim());
        }
        await GitCli.RunAsync(Root, "branch", "after");
        await GitCli.RunAsync(Root, "fsck", "--strict");
    }
}
