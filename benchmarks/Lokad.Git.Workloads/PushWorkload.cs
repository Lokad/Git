using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal sealed class PushWorkload : IDisposable
{
    private const string Branch = "refs/heads/main", Tag = "refs/tags/v1";
    private readonly ReaderFixture _source;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-push-");
    private readonly GitIdentity _actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private readonly GitPushOptions _options = new() { Atomic = true };
    private readonly Repository _repo;
    private readonly bool _first;
    private readonly bool _increment;
    private Repository _target;
    private GitPushUpdate[] _updates;
    private int _step;
    internal long Bytes { get; private set; }

    internal PushWorkload(string name, bool sha256)
    {
        _first = name == "push-first";
        _increment = name == "push-incremental";
        _source = new ReaderFixture(sha256, false);
        _repo = Repository.Open(_source.DirectoryPath);
        _target = Create();
        _repo.AddRemote("deploy", _target.GitDirectory);
        _updates = [new(Branch, ObjectId.Parse(_source.TipId)), new(Tag, ObjectId.Parse(_source.TagId))];
        if (!_first)
        {
            if (Push().Updates.Any(r => r.Status != GitPushStatus.Updated))
                throw new InvalidDataException("Failed to prepare push.");
            if (_increment) Advance();
        }
    }

    private Repository Create() => Repository.Init(Path.Combine(_root.FullName, "target"),
        new() { Bare = true, Format = _repo.Format });

    private void Advance()
    {
        // Sibling commits keep the reachable graph size constant. Every
        // change requires a fresh lease and sends one new packed commit.
        _step++;
        var next = _source.Commit(_source.TipTreeId, _source.TipId, 1700000500 + _step, $"update {_step}\n");
        _updates = [new(Branch, ObjectId.Parse(next), Lease: new(_updates[0].Target))];
    }

    internal GitPushResult Push() => _repo.Push("deploy", _updates, _actor, _options);

    internal bool Check(GitPushResult result)
    {
        int count = _first ? _source.Objects.Count : _increment ? 1 : 0;
        var expected = count > 0 ? GitPushStatus.Updated : GitPushStatus.UpToDate;
        if (result.Updates.Count != _updates.Length || result.Updates.Any(r => r.Status != expected) ||
            result.PackedObjects != count || (count == 0) != (result.PackBytes == 0) ||
            _target.Resolve("main") != _updates[0].Target || _target.PeelTag("v1") != ObjectId.Parse(_source.TaggedCommitId))
            return false;
        Bytes += result.PackBytes;
        if (_increment) Advance();
        if (_first)
        {
            Directory.Delete(_target.GitDirectory, recursive: true);
            _target = Create();
        }
        return true;
    }

    public void Dispose()
    {
        _source.Dispose();
        _root.Delete(recursive: true);
    }
}
