using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class MirrorTests : IDisposable
{
    private static readonly GitIdentity Actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-mirror-");
    private string Mirror => Path.Combine(_root.FullName, "mirror");
    public void Dispose() => _root.Delete(recursive: true);

    [Theory]
    [InlineData(true, false, GitReferenceStorage.Files)]
    [InlineData(false, false, GitReferenceStorage.Files)]
    [InlineData(true, true, GitReferenceStorage.Files)]
    [InlineData(false, true, GitReferenceStorage.Files)]
    [InlineData(true, false, GitReferenceStorage.Reftable)]
    [InlineData(false, false, GitReferenceStorage.Reftable)]
    [InlineData(true, true, GitReferenceStorage.Reftable)]
    [InlineData(false, true, GitReferenceStorage.Reftable)]
    public async Task HeldReadersSurviveUpdatesAndRewrites(bool sha256, bool scoped, GitReferenceStorage storage) =>
        await Interleave(sha256, scoped, storage, git: false);

    [GitTheory]
    [InlineData(true, false, GitReferenceStorage.Files)]
    [InlineData(false, true, GitReferenceStorage.Files)]
    [InlineData(true, true, GitReferenceStorage.Reftable)]
    [InlineData(false, false, GitReferenceStorage.Reftable)]
    public async Task HeldReadersSurviveIndependentGitRepacks(bool sha256, bool scoped, GitReferenceStorage storage) =>
        await Interleave(sha256, scoped, storage, git: true);

    private async Task Interleave(bool sha256, bool scoped, GitReferenceStorage storage, bool git)
    {
        using var source = new ReaderFixture(sha256, false);
        var repo = Create();
        string prefix = scoped ? "refs/build/" : "refs/heads/";
        string branch = prefix + "main";
        var options = new GitFetchOptions
        {
            Force = true, Prune = true, RefSpecs = scoped ? ["+refs/heads/*:refs/build/*"] : ["*:*"],
            Tags = scoped ? GitFetchTags.None : GitFetchTags.All, WriteFetchHead = !scoped
        };
        repo.Fetch("origin", Actor, options);
        var tip = ObjectId.Parse(source.TipId);
        if (scoped) repo.UpdateReferences([new("refs/pins/keep", null, new(tip))], Actor, "pin");
        for (int i = 0; i < 6; i++)
        {
            ObjectId old = repo.Resolve(branch);
            using var history = repo.WalkHistory(old).GetEnumerator();
            using var tree = repo.EnumerateFiles(old).GetEnumerator();
            using var blob = repo.OpenBlob(ObjectId.Parse(source.BlobId));
            Assert.True(history.MoveNext());
            Assert.True(tree.MoveNext());
            var expected = repo.WalkHistory(old).Select(c => c.Id).Skip(1).ToArray();
            string parent = i % 2 == 0 ? old.ToString() : source.FirstCommitId;
            var id = ObjectId.Parse(source.Commit(source.TipTreeId, parent, 1700000400 + i, $"change {i}\n"));
            Assert.Throws<GitObjectNotFoundException>(() => repo.ReadObject(id));
            UpdateSource(source, id, i % 2 == 0);
            int missing = 1;
            if (git && !scoped)
            {
                // A repack may discard a deleted topic's unreferenced
                // objects. Count what the next fetch actually needs.
                var required = await GitCli.RunAsync(source.DirectoryPath, "rev-list", "--objects", "--no-object-names", "--all");
                var present = await GitCli.RunAsync(Mirror, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)");
                missing = System.Text.Encoding.ASCII.GetString(required).Split('\n')
                    .Except(System.Text.Encoding.ASCII.GetString(present).Split('\n')).Count();
            }
            using var pause = new ManualResetEventSlim();
            using var resume = new ManualResetEventSlim();
            var update = Task.Run(() => repo.FetchLocal(repo.FindRemote("origin")!, Actor, options, default, () =>
            {
                pause.Set();
                if (!resume.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException();
            }));
            try
            {
                Assert.True(pause.Wait(TimeSpan.FromSeconds(15)));
                Assert.Equal(old, repo.Resolve(branch));
                Assert.Equal(id, repo.ReadCommit(id).Id);
            }
            finally { resume.Set(); }
            Assert.Equal(missing, (await update).ReceivedObjects);
            Assert.Equal(id, repo.Resolve(branch));
            Assert.Equal(i % 2 == 0, repo.FindReference(prefix + "topic") != null);
            if (scoped)
            {
                Assert.Equal(tip, repo.Resolve("refs/pins/keep"));
                Assert.Null(repo.FindReference("refs/tags/v1"));
                Assert.False(File.Exists(Path.Combine(Mirror, "FETCH_HEAD")));
            }
            else Assert.Equal(id, repo.Resolve("v1"));
            if (git)
            {
                await GitCli.RunAsync(Mirror, "repack", "-ad");
                await GitCli.RunAsync(Mirror, "pack-refs", "--all", "--prune");
            }
            else
            {
                var result = repo.Repack();
                Assert.Equal(0, result.PrunedObjects);
                Assert.Single(Directory.GetFiles(Path.Combine(Mirror, "objects", "pack"), "*.idx"));
            }
            List<ObjectId> actual = [];
            while (history.MoveNext()) actual.Add(history.Current.Id);
            Assert.Equal(expected, actual);
            Assert.True(tree.MoveNext());
            Assert.Equal(new GitPath(ReaderFixture.FilePath), tree.Current.Path);
            var bytes = new byte[ReaderFixture.FileContent.Length];
            blob.ReadExactly(bytes);
            Assert.Equal(ReaderFixture.FileContent, bytes);
            Assert.Equal(0, repo.Fetch("origin", Actor, options).ReceivedObjects);
            Assert.Equal(id, repo.Resolve(branch));
        }
        if (git) await GitCli.RunAsync(Mirror, "fsck", "--strict");
        else
        {
            var before = repo.EnumerateReferences().Select(r => (r.Name, r.Id)).ToArray();
            repo.Repack(pruneUnreachable: true);
            var fresh = Repository.Open(Mirror);
            Assert.Equal(before, fresh.EnumerateReferences().Select(r => (r.Name, r.Id)));
            foreach (var (_, id) in before) Assert.NotEmpty(fresh.WalkHistory(id!.Value));
            Assert.Equal(0, fresh.Fetch("origin", Actor, options).ReceivedObjects);
        }

        Repository Create()
        {
            var result = Repository.Init(Mirror, new()
            {
                Bare = true, Format = ObjectId.Parse(source.TipId).Format, ReferenceStorage = storage
            });
            result.AddRemote("origin", source.DirectoryPath);
            return result;
        }
    }

    private static void UpdateSource(ReaderFixture source, ObjectId id, bool topic)
    {
        string Ref(string name) => Path.Combine(source.DirectoryPath, "refs", name);
        File.WriteAllText(Ref("heads/main"), id + "\n");
        File.WriteAllText(Ref("tags/v1"), id + "\n");
        if (topic) File.WriteAllText(Ref("heads/topic"), source.TaggedCommitId + "\n");
        else File.Delete(Ref("heads/topic"));
    }

    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReusesBuildCheckoutThroughForcedUpdateAndBranchDeletion(bool sha256)
    {
        using var source = new ReaderFixture(sha256, false);
        var mirror = Repository.Clone(source.DirectoryPath, Mirror, bare: true);
        string work = Path.Combine(_root.FullName, "build");
        var clone = Repository.Clone(Mirror, work);
        var settings = new GitFetchOptions { Prune = true, RefSpecs = ["+*:*"] };
        var next = ObjectId.Parse(source.Commit(source.TipTreeId, source.TipId, 1700000400, "change\n"));
        foreach (var requested in new[] { next, ObjectId.Parse(source.TaggedCommitId) })
        {
            bool topic = requested == next;
            UpdateSource(source, requested, topic);
            mirror.Fetch("origin", Actor, settings);
            File.WriteAllText(Path.Combine(work, ReaderFixture.FilePath), "edited");
            File.WriteAllText(Path.Combine(work, ".gitignore"), "outputs/\n");
            Directory.CreateDirectory(Path.Combine(work, "outputs"));
            File.WriteAllText(Path.Combine(work, "outputs", "stale"), "artifact");
            clone.HardReset(clone.Resolve("HEAD"), Actor, Mirror);
            clone.Clean(new() { Delete = true, ExpectedOrigin = Mirror, Directories = true, IncludeIgnored = true });
            clone.Fetch("origin", Actor, new() { Prune = true, Tags = GitFetchTags.None });
            Assert.Equal(topic, clone.FindReference("refs/remotes/origin/topic") != null);
            Assert.Equal(requested, clone.Resolve("origin/main"));
            clone.Checkout(requested.ToString(), Actor);
            Assert.Null(clone.FindReference("HEAD")?.SymbolicTarget);
            var fresh = Path.Combine(_root.FullName, "fresh-" + requested);
            await GitCli.RunAsync(_root.FullName, "clone", "--no-local", "-c",
                OperatingSystem.IsWindows() ? "core.symlinks=false" : "core.symlinks=true", Mirror, fresh);
            await GitCli.RunAsync(fresh, "checkout", "--detach", requested.ToString());
            await Equal("rev-parse", "HEAD");
            await Equal("ls-files", "-z", "--stage");
            await Equal("status", "--ignored", "--porcelain");
            await GitCli.RunAsync(work, "fsck", "--strict");
            async Task Equal(params string[] args) =>
                Assert.Equal(await GitCli.RunAsync(fresh, args), await GitCli.RunAsync(work, args));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReopensAndRetriesAfterCancellationOrPublicationFailure(bool cancel)
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Clone(source.DirectoryPath, Mirror, bare: true);
        var original = repo.EnumerateReferences().ToArray();
        var options = new GitFetchOptions { Prune = true, Force = true, RefSpecs = ["*:*"] };
        var id = ObjectId.Parse(source.Commit(source.TipTreeId, source.TipId, 1700000400, "change\n"));
        UpdateSource(source, id, true);
        using var stop = new CancellationTokenSource();
        int publishes = 0;
        void Attempt() => repo.FetchLocal(repo.FindRemote("origin")!, Actor, options, stop.Token, () =>
        {
            if (cancel) stop.Cancel();
        }, (step, _) =>
        {
            if (step == ReferenceWriteStep.Publish && ++publishes == 3) throw new IOException("injected");
        });
        if (cancel) Assert.Throws<OperationCanceledException>(Attempt);
        else Assert.Throws<IOException>(Attempt);
        var reopened = Repository.Open(Mirror);
        Assert.Equal(original, reopened.EnumerateReferences());
        Assert.False(File.Exists(Path.Combine(Mirror, "FETCH_HEAD")));
        Assert.Empty(Directory.GetFiles(Mirror, "*.lock", SearchOption.AllDirectories));
        Assert.Empty(Directory.GetDirectories(Path.Combine(Mirror, "objects"), "incoming-*"));
        Assert.Equal(0, reopened.Fetch("origin", Actor, options).ReceivedObjects);
        var fresh = Repository.Clone(source.DirectoryPath, Path.Combine(_root.FullName, "fresh"), bare: true);
        Assert.Equal(fresh.EnumerateReferences(), reopened.EnumerateReferences());
    }
}
