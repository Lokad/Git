using Lokad.NGit;
using Lokad.NGit.Fixtures;

foreach (bool sha256 in new[] { false, true })
{
    using var fixture = new ReaderFixture(sha256, packed: false);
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
