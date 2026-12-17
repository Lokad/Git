using Lokad.Git;
using Lokad.Git.Fixtures;

foreach (bool sha256 in new[] { false, true })
{
    using var fixture = new ReaderFixture(sha256, packed: false);
    var destination = Repository.Init(Path.Combine(fixture.DirectoryPath, "new"), new()
    {
        Format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1,
        ReferenceStorage = GitReferenceStorage.Reftable,
        InitialBranch = "trunk"
    });
    destination.AddRemote("origin", "file:///local");
    destination.SetRemoteUrls("origin", ["file:///updated"]);
    destination.SetConfigValues("branch", "trunk", "remote", ["origin"]);
    destination.SetConfigValues("branch", "trunk", "merge", ["refs/heads/trunk"]);
    if (destination.FindUpstream()?.TrackingRef != "refs/remotes/origin/trunk" ||
        destination.FindRemote("origin")?.FetchUrls.Single() != "file:///updated" ||
        destination.WriteObject(GitObjectKind.Blob, ReaderFixture.FileContent).ToString() != fixture.BlobId)
        throw new InvalidOperationException("The packaged writer returned an unexpected result.");
    foreach (var (hex, type, data) in fixture.Objects)
        destination.WriteObject(Enum.Parse<GitObjectKind>(type, ignoreCase: true), data, ObjectId.Parse(hex));
    var value = new GitReferenceValue(ObjectId.Parse(fixture.TipId));
    var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    destination.UpdateReferences([
        new("refs/heads/trunk", null, value), new("refs/remotes/origin/trunk", null, value)
    ], actor, "initialize");
    if (Repository.Open(destination.GitDirectory).ReferenceStorage != GitReferenceStorage.Reftable ||
        destination.ResolveCommit("HEAD") != value.Id || destination.ResolveCommit("@{u}") != value.Id)
        throw new InvalidOperationException("The packaged reference transaction failed.");
    var repository = Repository.Open(fixture.DirectoryPath);
    Verify();
    fixture.Repack();
    Verify();
    var copies = Directory.CreateTempSubdirectory("lokad-package-");
    try
    {
        var bare = Repository.CloneBare(fixture.DirectoryPath, Path.Combine(copies.FullName, "bare"));
        string path = Path.Combine(copies.FullName, "working");
        var clone = Repository.Clone(bare.GitDirectory, path);
        await TransferChecks.VerifyAsync(bare.GitDirectory, copies.FullName, clone, new(), default);
        await TransferChecks.VerifyPushAsync(bare.GitDirectory, copies.FullName, clone, new(), default);
        File.WriteAllText(Path.Combine(path, ReaderFixture.FilePath), "edited");
        File.WriteAllText(Path.Combine(path, "temporary"), "remove");
        clone.HardReset(clone.Resolve("HEAD"), actor, bare.GitDirectory);
        var deleted = clone.Clean(new() { Delete = true, ExpectedOrigin = bare.GitDirectory });
        if (deleted.Single() != new GitPath("temporary") || clone.Checkout("v1", actor).ToString() != fixture.TaggedCommitId ||
            !File.ReadAllBytes(Path.Combine(path, ReaderFixture.FilePath)).SequenceEqual(ReaderFixture.TaggedFileContent))
            throw new InvalidOperationException("The packaged checkout failed.");
        clone.CreateBranch("topic", clone.Resolve("HEAD"), actor);
        clone.Checkout("topic", actor);
        File.WriteAllText(Path.Combine(path, "notes.txt"), "notes\n");
        clone.StagePattern("*.txt");
        var commit = clone.Commit(actor, actor, "add notes\n"u8);
        clone.RenameBranch("topic", "test", actor);
        var tagId = clone.CreateAnnotatedTag("test-tag", commit, actor, "release\n"u8);
        if (clone.Resolve("test") != commit || clone.PeelTag("test-tag") != commit ||
            clone.ReadTag(tagId).TargetId != commit || clone.Status().Count != 0 ||
            clone.ReadText(commit, new("notes.txt")) != "notes\n")
            throw new InvalidOperationException("The packaged authoring workflow failed.");
        var parent = clone.Resolve("HEAD~1");
        clone.HardReset(parent, actor, bare.GitDirectory);
        var merged = clone.Merge(commit, actor, GitMergeMode.NoFastForward);
        if (!clone.ReadCommit(merged.Head).Parents.SequenceEqual([parent, commit]) ||
            GitDiffStat.Summarize(clone.Diff(parent, merged.Head)) != new GitDiffStat(1, 0, 1, 0) ||
            clone.Repack().PrunedObjects != 0 || Repository.Open(path).PeelTag("test-tag") != commit)
            throw new InvalidOperationException("The packaged integration and maintenance workflow failed.");
    }
    finally { copies.Delete(recursive: true); }

    void Verify()
    {
        var tip = repository.ReadCommit(repository.ResolveCommit("main"));
        var tag = repository.ReadCommit(repository.ResolveCommit("v1"));
        using var file = repository.OpenFile(tip.Id, new GitPath(ReaderFixture.FilePath));
        using var bytes = new MemoryStream();
        file.CopyTo(bytes);
        if (tip.Id.ToString() != fixture.TipId || tag.Id.ToString() != fixture.TaggedCommitId ||
            tip.Parents.Single() != tag.Id || !ReaderFixture.FileContent.SequenceEqual(bytes.ToArray()) ||
            !repository.Compare(tag.Id, tip.Id).Select(change => change.Path.ToString())
                .SequenceEqual(["data.bin", ReaderFixture.FilePath, "old.txt", "run.sh"]))
            throw new InvalidOperationException("The packaged reader returned an unexpected snapshot.");
    }
}

Console.WriteLine($"Verified packaged repository operations on {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}.");
