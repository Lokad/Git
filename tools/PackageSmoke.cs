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
