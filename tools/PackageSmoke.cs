using System.IO.Compression;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using Lokad.Git;
using Lokad.Git.Fixtures;

VerifySymbols(args[0], args[1]);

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
        var bare = Repository.Clone(fixture.DirectoryPath, Path.Combine(copies.FullName, "bare"), bare: true);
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
        var (tag, tip) = repository.ReadCommitPair("refs/tags/v1", "main");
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

static void VerifySymbols(string symbols, string target)
{
    // Compare the symbols with the actual assembly selected by NuGet.
    using var library = File.OpenRead(typeof(Repository).Assembly.Location);
    using var pe = new PEReader(library);
    using var archive = ZipFile.OpenRead(symbols);
    using var entry = archive.GetEntry($"lib/{target}/Lokad.Git.pdb")!.Open();
    using var stream = new MemoryStream();
    entry.CopyTo(stream);
    stream.Position = 0;
    using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
    var reader = provider.GetMetadataReader();
    var id = new BlobContentId(reader.DebugMetadataHeader!.Id);
    var code = pe.ReadDebugDirectory().Single(d => d.Type == DebugDirectoryEntryType.CodeView);
    if (pe.ReadCodeViewDebugDirectoryData(code).Guid != id.Guid || code.Stamp != id.Stamp)
        throw new InvalidDataException($"The {target} symbols do not match the loaded library.");

    var embeddedSource = new Guid("0e8a571b-6926-466e-b4ad-8ab04611f5fe");
    if (reader.Documents.Count == 0 || reader.Documents.Any(document =>
        !reader.GetCustomDebugInformation(document).Any(handle =>
            reader.GetGuid(reader.GetCustomDebugInformation(handle).Kind) == embeddedSource)))
        throw new InvalidDataException($"The {target} symbols lack embedded sources.");
}
