using BenchmarkDotNet.Attributes;
using Lokad.NGit.Fixtures;

namespace Lokad.NGit.Benchmarks;

[MemoryDiagnoser]
public class ReaderBenchmarks
{
    [Params(false, true)]
    public bool Sha256 { get; set; }

    [Params(false, true)]
    public bool Packed { get; set; }

    private ReaderFixture _fixture = null!;
    private Repository _repository = null!;
    private ObjectId _tip, _tagged;
    private readonly GitPath _path = new(ReaderFixture.FilePath);
    internal string DirectoryPath => _fixture.DirectoryPath;
    internal ObjectId Tip => _tip;
    internal ObjectId Tagged => _tagged;

    [GlobalSetup]
    public void Setup()
    {
        _fixture = new ReaderFixture(Sha256, Packed);
        _repository = OpenRepository();
        _tip = ObjectId.Parse(_fixture.TipId);
        _tagged = ObjectId.Parse(_fixture.TaggedCommitId);
        Verify();
    }

    [GlobalCleanup]
    public void Cleanup() => _fixture?.Dispose();

    // A fresh repository instance, with no attempt to evict the OS file cache.
    [Benchmark]
    public Repository OpenRepository() => Repository.Open(_fixture.DirectoryPath);

    [Benchmark]
    public GitCommit ReadTip() => _repository.ReadCommit(_tip);

    [Benchmark]
    public int CountChangedPaths() => _repository.Compare(_tagged, _tip).Count();

    [Benchmark]
    public (GitCommit Release, GitCommit Tip, int Changes, int Commits) InspectRelease() => Inspect(Stream.Null, false);

    [Benchmark]
    public (GitCommit Release, GitCommit Tip, int Changes, int Commits) InspectReleasePair() => Inspect(Stream.Null, true);

    private (GitCommit Release, GitCommit Tip, int Changes, int Commits) Inspect(Stream output, bool pair)
    {
        var (release, tip) = pair
            ? _repository.ReadCommitPair("v1", "main")
            : (_repository.ReadCommit(_repository.ResolveCommit("v1")), _repository.ReadCommit(_repository.ResolveCommit("main")));
        using var file = _repository.OpenFile(tip.Id, _path);
        file.CopyTo(output);
        return (release, tip, _repository.Compare(release.Id, tip.Id).Count(),
            _repository.WalkFirstParent(tip.Id, 3).Count());
    }

    private void Verify()
    {
        Verify(false);
        Verify(true);
    }

    private void Verify(bool pair)
    {
        using var content = new MemoryStream();
        var result = Inspect(content, pair);
        var paths = _repository.Compare(_tagged, _tip).Select(change => change.Path.ToString());
        if (result.Release.Id != _tagged || result.Release.Subject != "Add documentation" ||
            result.Tip.Id != _tip || result.Tip.Subject != "Update documentation" ||
            result.Commits != 3 || result.Changes != 4 ||
            !content.ToArray().AsSpan().SequenceEqual(ReaderFixture.FileContent) ||
            !paths.SequenceEqual(["data.bin", ReaderFixture.FilePath, "old.txt", "run.sh"]) ||
            ReadTip().TreeId.ToString() != _fixture.TipTreeId || CountChangedPaths() != 4)
        {
            throw new InvalidOperationException("The reader benchmark produced unexpected results.");
        }
    }
}
