using Lokad.Git;
using Lokad.Git.Fixtures;

foreach (bool sha256 in new[] { false, true })
{
    using var fixture = new ReaderFixture(sha256, packed: false);
    var destination = Repository.Init(Path.Combine(fixture.DirectoryPath, "new"), new()
    {
        Format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1,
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
    destination.UpdateReferences([
        new("refs/heads/trunk", null, value), new("refs/remotes/origin/trunk", null, value)
    ], new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100)), "initialize");
    if (destination.ResolveCommit("HEAD") != value.Id || destination.ResolveCommit("@{u}") != value.Id)
        throw new InvalidOperationException("The packaged reference transaction failed.");
    var repository = Repository.Open(fixture.DirectoryPath);
    Verify();
    fixture.Repack();
    Verify();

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

Console.WriteLine($"Verified packaged reader on {System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription}.");
