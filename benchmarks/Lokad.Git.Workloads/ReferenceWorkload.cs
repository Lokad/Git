using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// Generate the same logical refs and object pack in both storage formats.
// Populate packed-refs directly to avoid timing thousands of setup fsyncs.
internal sealed class ReferenceWorkload : IDisposable
{
    private const string Main = "refs/heads/main", Remote = "refs/remotes/origin/main";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-refs-");
    private readonly GitIdentity _actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private readonly ObjectId _tip, _prior;
    private readonly Repository _reader;
    private readonly string[] _names;
    private readonly GitReferenceUpdate[] _forward, _back;
    private ObjectId _current;

    internal ReferenceWorkload(GitReferenceStorage storage, int count, bool sha256)
    {
        using var fixture = new ReaderFixture(sha256, true);
        _tip = _current = ObjectId.Parse(fixture.TipId);
        _prior = ObjectId.Parse(fixture.TaggedCommitId);
        _reader = Repository.Init(_root.FullName, new() { Format = _tip.Format, Bare = true, ReferenceStorage = storage });
        foreach (var file in Directory.EnumerateFiles(Path.Combine(fixture.DirectoryPath, "objects", "pack")))
            File.Copy(file, Path.Combine(_root.FullName, "objects", "pack", Path.GetFileName(file)));

        _names = [Main, Remote, .. Enumerable.Range(0, count - 2).Select(i => $"refs/tags/t-{i:D6}")];
        if (storage == GitReferenceStorage.Files)
            File.WriteAllLines(Path.Combine(_root.FullName, "packed-refs"), _names.Select(name => $"{_tip} {name}"));
        else
            _reader.UpdateReferences(_names.Select(name => new GitReferenceUpdate(name, null, new(_tip))).ToArray(),
                _actor, "initial");
        _reader.SetConfigValues("core", null, "logallrefupdates", ["true"]);
        _forward = [new(Main, new(_prior), new(_tip)), new(Remote, new(_prior), new(_tip))];
        _back = [new(Main, new(_tip), new(_prior)), new(Remote, new(_tip), new(_prior))];
        if (!CheckAll(Enumerate())) throw new InvalidDataException("Incorrect initial references.");
    }

    internal GitReference? Lookup() => _reader.FindReference("main");
    internal GitReference? Open() => Repository.Open(_root.FullName).FindReference("main");
    internal bool Check(GitReference? reference) => reference == new GitReference(Main, _current);
    internal GitReference[] Enumerate() => _reader.EnumerateReferences().ToArray();

    internal bool CheckAll(GitReference[] result)
    {
        if (result.Length != _names.Length) return false;
        for (int i = 0; i < _names.Length; i++)
            if (result[i] != new GitReference(_names[i], i < 2 ? _current : _tip)) return false;
        return true;
    }

    internal ObjectId Publish()
    {
        var updates = _current == _tip ? _back : _forward;
        _reader.UpdateReferences(updates, _actor, "advance");
        return _current = _current == _tip ? _prior : _tip;
    }

    internal bool CheckBatch(ObjectId id) => _reader.FindReference(Main)?.Id == id &&
        _reader.FindReference(Remote)?.Id == id && _reader.FindReference("HEAD")?.Id == id;
    public void Dispose() => _root.Delete(true);
}
