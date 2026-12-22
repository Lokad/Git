using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class RepositoryTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReadsAllObjectsAndRevisionsAcrossRepack(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, packed: false);
        var repository = Repository.Open(fixture.DirectoryPath);
        Assert.True(repository.IsBare);
        Assert.Null(repository.WorkingDirectory);
        Assert.Equal(sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1, repository.Format);
        Verify();
        fixture.Repack();
        Verify();

        void Verify()
        {
            foreach (var (hex, type, data) in fixture.Objects)
            {
                var id = ObjectId.Parse(hex);
                Assert.Equal(id, repository.Resolve(hex));
                Assert.Equal(id, repository.Resolve(hex[..7].ToUpperInvariant()));
                using var obj = repository.ReadObject(id);
                Assert.Equal(id, obj.Id);
                Assert.Equal(type, obj.Kind.ToString().ToLowerInvariant());
                Assert.Equal(data.Length, obj.Length);
                var actual = new byte[data.Length];
                obj.Content.ReadExactly(actual);
                Assert.Equal(data, actual);
                Assert.Equal(-1, obj.Content.ReadByte());
            }
            Assert.Equal(3, repository.EnumerateReferences().Count());
            var tip = repository.ResolveCommit("main");
            Assert.Equal(tip, repository.Resolve("HEAD"));
            Assert.Equal(tip, repository.Resolve("refs/heads/main^0"));
            Assert.Equal(fixture.TipId, tip.ToString());
            var tagId = repository.Resolve("refs/tags/v1");
            var tag = repository.ReadTag(tagId);
            Assert.Equal(fixture.TagId, tag.Id.ToString());
            Assert.Equal("v1", tag.Name);
            Assert.Equal("Ty Tagger", tag.Tagger!.Name);
            Assert.Equal("First release\n"u8.ToArray(), tag.RawMessage.ToArray());
            Assert.Equal(GitObjectKind.Commit, tag.TargetKind);
            Assert.Equal(fixture.TaggedCommitId, tag.TargetId.ToString());
            Assert.Equal(tag.TargetId, repository.Resolve("v1^{}"));
            Assert.Equal(tag.TargetId, repository.Resolve("v1^{commit}"));
            Assert.Equal(tag.TargetId, repository.ResolveCommit("v1"));
            Assert.Equal(tag.TargetId, repository.Resolve("HEAD^"));
            Assert.Equal(repository.Resolve("light"), repository.Resolve("v1~"));
            Assert.Equal(repository.Resolve("light"), repository.Resolve("@~2"));
            Assert.Equal(fixture.FirstCommitId, repository.Resolve("v1^1").ToString());
            Assert.Equal(fixture.TipTreeId, repository.Resolve("HEAD^{tree}").ToString());
            var commit = repository.ReadCommit(tip);
            Assert.Equal(fixture.TipTreeId, commit.TreeId.ToString());
            Assert.Equal(tag.TargetId, Assert.Single(commit.Parents));
            Assert.Equal("Update documentation", commit.Subject);
            Assert.Equal("Second edition.\n", commit.Body);
            Assert.Equal("Ada Author", commit.Author.Name);
            Assert.Equal("ada@example.org", commit.Author.Email);
            Assert.Equal(1700000200, commit.Author.When.ToUnixTimeSeconds());
            Assert.Equal(TimeSpan.FromMinutes(330), commit.Author.When.Offset);
            Assert.Equal("Cy Committer", commit.Committer.Name);
            Assert.Equal(1700000210, commit.Committer.When.ToUnixTimeSeconds());
            Assert.Equal(TimeSpan.FromMinutes(-210), commit.Committer.When.Offset);
            Assert.Equal([fixture.TipId, fixture.TaggedCommitId, fixture.FirstCommitId],
                repository.WalkFirstParent(tip, 4).Select(c => c.Id.ToString()));
        }
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("packed")]
    [InlineData("grafts")]
    [InlineData("promisor")]
    [InlineData("alternates")]
    public void RefusesHistoryAndObjectOverridesAtOpen(string kind)
    {
        using var fixture = new ReaderFixture(false, false);
        var directory = fixture.DirectoryPath;
        switch (kind)
        {
            case "replace":
                var refs = Directory.CreateDirectory(Path.Combine(directory, "refs", "replace"));
                File.WriteAllText(Path.Combine(refs.FullName, fixture.TipId), fixture.FirstCommitId + "\n");
                break;
            case "packed":
                File.WriteAllText(Path.Combine(directory, "packed-refs"),
                    $"{fixture.FirstCommitId} refs/replace/{fixture.TipId}\n");
                break;
            case "grafts":
                Directory.CreateDirectory(Path.Combine(directory, "info"));
                File.WriteAllText(Path.Combine(directory, "info", "grafts"), fixture.TipId + "\n");
                break;
            case "promisor":
                File.AppendAllText(Path.Combine(directory, "config"), "[remote \"origin\"]\npromisor = true\n");
                break;
            case "alternates":
                Directory.CreateDirectory(Path.Combine(directory, "objects", "info"));
                File.WriteAllText(Path.Combine(directory, "objects", "info", "alternates"), "other\n");
                break;
        }
        Assert.Throws<NotSupportedException>(() => Repository.Open(directory));
    }

    [Fact]
    public void TagChainsVerifyTheirTargetsAndObserveMovingRefs()
    {
        using var fixture = new ReaderFixture(true, packed: true);
        var reader = Repository.Open(fixture.DirectoryPath);
        var path = Path.Combine(fixture.DirectoryPath, "refs/tags/nested");
        string Tag(string target, string kind) => fixture.WriteLoose("tag", Encoding.UTF8.GetBytes(
            $"object {target}\ntype {kind}\ntag outer\n\nrelease"));
        var outer = Tag(fixture.TagId, "tag");
        File.WriteAllText(path, Tag(outer, "tag"));
        var old = reader.ResolveCommit("nested");
        Assert.Equal(fixture.TaggedCommitId, old.ToString());
        File.WriteAllText(path, Tag(fixture.TipId, "commit"));
        Assert.Equal(fixture.TipId, reader.ResolveCommit("nested").ToString());
        Assert.Equal(old, reader.ReadCommit(old).Id);
        File.WriteAllText(path, Tag(fixture.TagId, "commit"));
        Assert.Throws<InvalidDataException>(() => reader.ResolveCommit("nested"));
        File.WriteAllText(path, Tag(fixture.BlobId, "blob"));
        Assert.Throws<InvalidOperationException>(() => reader.ResolveCommit("nested"));
        Assert.Equal(fixture.BlobId, reader.Resolve("nested^{blob}").ToString());
    }

    [Fact]
    public void DistinguishesAbsentAmbiguousUnbornAndIncompleteHistory()
    {
        using var fixture = new ReaderFixture(false, packed: true);
        var repository = Repository.Open(fixture.DirectoryPath);
        var tip = repository.Resolve("HEAD");
        var missing = new string('1', 40);
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs/heads/broken"), missing);
        Assert.Throws<GitObjectNotFoundException>(() => repository.Resolve("broken"));
        Assert.Throws<KeyNotFoundException>(() => repository.Resolve("absent"));
        Assert.Throws<KeyNotFoundException>(() => repository.Resolve("main^2"));
        Assert.Throws<FormatException>(() => repository.Resolve("main~123456789012345"));
        Assert.Throws<ArgumentException>(() => repository.ReadObject(new ObjectId(new byte[32])));
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "shallow"), fixture.TaggedCommitId + "\n");
        Assert.Equal(2, repository.WalkFirstParent(tip, 2).Count());
        Assert.Throws<ShallowHistoryException>(() => repository.WalkFirstParent(tip, 3).ToArray());
        Assert.Throws<ShallowHistoryException>(() => repository.Resolve("main~2"));
        Assert.Throws<OperationCanceledException>(() => repository.ResolveCommit("HEAD", new CancellationToken(true)));

        using var empty = new ReaderFixture(false, false, empty: true);
        var unborn = Repository.Open(empty.DirectoryPath);
        Assert.Null(unborn.FindReference("HEAD")!.Id);
        Assert.Throws<KeyNotFoundException>(() => unborn.Resolve("HEAD"));
        var prefixes = new HashSet<string>();
        for (int i = 0; i < 2000; i++)
        {
            var id = empty.WriteLoose("blob", BitConverter.GetBytes(i));
            if (prefixes.Add(id[..4])) continue;
            Assert.Throws<AmbiguousRevisionException>(() => unborn.Resolve(id[..4]));
            Assert.Equal(id, unborn.Resolve(id).ToString());
            return;
        }
        Assert.Fail("Expected a four-digit prefix collision.");
    }

    [Theory]
    [InlineData("First\n  \n\t\nbody\n", "First", "body\n")]
    [InlineData("\nFirst \r\nnext\r\n\r\n  body\r\n", "First next", "  body\r\n")]
    [InlineData("First\n  continuation\n\nbody", "First   continuation", "body")]
    [InlineData("no newline", "no newline", "")]
    [InlineData("", "", "")]
    public void SubjectAndBodyFollowGitParagraphBoundaries(string message, string subject, string body)
    {
        using var fixture = new ReaderFixture(false, false);
        var header = $"tree {fixture.TipTreeId}\nauthor A <a> 1 +0000\ncommitter B <b> 2 +0000\n\n";
        var id = ObjectId.Parse(fixture.WriteLoose("commit", Encoding.UTF8.GetBytes(header + message)));
        var commit = Repository.Open(fixture.DirectoryPath).ReadCommit(id);
        Assert.Equal(Encoding.UTF8.GetBytes(message), commit.RawMessage.ToArray());
        Assert.Equal(subject, commit.Subject);
        Assert.Equal(body, commit.Body);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RejectsNullLinksInCommitsAndTags(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var repository = Repository.Open(fixture.DirectoryPath);
        var zero = new string('0', fixture.TipId.Length);
        ObjectId Write(string type, string data) => ObjectId.Parse(fixture.WriteLoose(type, Encoding.UTF8.GetBytes(data)));
        const string identities = "author A <a> 1 +0000\ncommitter B <b> 2 +0000\n\n";
        var noTree = Write("commit", $"tree {zero}\n{identities}");
        var noParent = Write("commit", $"tree {fixture.TipTreeId}\nparent {zero}\n{identities}");
        var noTarget = Write("tag", $"object {zero}\ntype commit\ntag v1\n\n");
        Assert.Throws<InvalidDataException>(() => repository.ReadCommit(noTree));
        Assert.Throws<InvalidDataException>(() => repository.ReadCommit(noParent));
        Assert.Throws<InvalidDataException>(() => repository.ReadTag(noTarget));
    }

    [Fact]
    public void PreservesMessageBytesAndSkipsMultilineHeaders()
    {
        using var fixture = new ReaderFixture(false, false);
        var repository = Repository.Open(fixture.DirectoryPath);
        var headers = Encoding.ASCII.GetBytes($"tree {fixture.TipTreeId}\n" +
            "author A <a> 1 +0000\ncommitter B <b> 2 -0030\nencoding ISO-8859-1\n" +
            "gpgsig line\n continuation\n \n last\n\n");
        byte[] raw = [.. "\nFirst\nnext\n\n"u8, 0xFF, 0, 10];
        var id = fixture.WriteLoose("commit", [.. headers, .. raw]);
        var commit = repository.ReadCommit(ObjectId.Parse(id));
        Assert.Equal(raw, commit.RawMessage.ToArray());
        Assert.Equal("ISO-8859-1", commit.EncodingName);
        Assert.Equal("First next", commit.Subject);
        Assert.Equal(TimeSpan.FromMinutes(-30), commit.Committer.When.Offset);
        Assert.Throws<InvalidDataException>(() => repository.ReadCommit(
            ObjectId.Parse(fixture.WriteLoose("commit", headers[..^1]))));
        Assert.Throws<InvalidDataException>(() => repository.ReadCommit(
            ObjectId.Parse(fixture.WriteLoose("commit", headers[1..]))));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ParallelReadersRetainSnapshotsWhilePacking(bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, false);
        var reader = Repository.Open(fixture.DirectoryPath);
        using var snapshot = reader.ReadObject(ObjectId.Parse(fixture.BlobId));
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var tasks = Enumerable.Range(0, 4).Select(_ => Task.Run(async () =>
        {
            await ready.Task;
            for (int i = 0; i < 12; i++)
            {
                Assert.Equal(fixture.TipId, reader.Resolve("main").ToString());
                Assert.Equal(fixture.BlobId, reader.Resolve(fixture.BlobId[..8]).ToString());
                Assert.Equal(fixture.TaggedCommitId, reader.ResolveCommit("v1").ToString());
            }
        })).ToArray();
        ready.SetResult();
        fixture.Repack();
        await Task.WhenAll(tasks);
        using var output = new MemoryStream();
        snapshot.Content.CopyTo(output);
        Assert.Equal(ReaderFixture.FileContent, output.ToArray());
    }
}
