using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal sealed partial class Workloads
{
    internal (ObjectId Tip, GitTreeEntry Entry, byte[] Bytes) BinaryFile(int size)
    {
        byte[] bytes = new byte[size];
        _random.NextBytes(bytes);
        bytes[0] = 0;
        var id = Add("blob", bytes);
        var tip = Commit(Tree([("100644 data.bin", id)]), 1);
        Publish(tip);
        _rows.Clear();
        return (tip, new(new("data.bin"), GitFileMode.Regular, id), bytes);
    }
}

internal sealed class BulkWorkload : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-bulk-");
    private readonly GitIdentity _actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private readonly string _name;
    private readonly Repository _source;
    private readonly ObjectId _tip;
    private readonly GitTreeEntry _file;
    private readonly byte[] _bytes, _read;
    private readonly GitPushUpdate[] _updates;
    private Repository? _destination;
    private string Target => Path.Combine(_root.FullName, "copy");
    internal long PackBytes { get; private set; }

    internal BulkWorkload(Workloads input, string name, int size)
    {
        _name = name;
        (_tip, _file, _bytes) = input.BinaryFile(size);
        _read = new byte[size];
        _source = Repository.Open(input.DirectoryPath);
        _source.AddRemote("deploy", Target);
        _updates = [new("refs/heads/main", _tip)];
        Prepare();
    }

    private void Prepare()
    {
        if (_name == "bulk-clone") return;
        _destination = Repository.Init(Target, new() { Bare = true, Format = _source.Format });
        if (_name == "bulk-fetch") _destination.AddRemote("origin", _source.GitDirectory);
    }

    internal (bool Success, long? Bytes) Run()
    {
        switch (_name)
        {
            case "bulk-fetch":
                var fetch = _destination!.Fetch("origin", _actor);
                return (fetch.ReceivedObjects == 3 && fetch.Updates.Count == 1, fetch.ReceivedBytes);
            case "bulk-push":
                var push = _source.Push("deploy", _updates, _actor);
                return (push.PackedObjects == 3 && push.Updates.Single().Status == GitPushStatus.Updated, push.PackBytes);
            case "bulk-clone":
                _destination = Repository.Clone(_source.GitDirectory, Target, bare: true);
                return (true, null);
            default: throw new InvalidOperationException();
        }
    }

    internal bool Check((bool Success, long? Bytes) result)
    {
        var repo = _destination!;
        string path = Directory.EnumerateFiles(Path.Combine(Target, "objects", "pack"), "*.pack").Single();
        long length = new FileInfo(path).Length;
        if (!result.Success || result.Bytes.HasValue && result.Bytes.Value != length || PackBytes != 0 && PackBytes != length ||
            repo.Resolve(_name == "bulk-fetch" ? "origin/main" : "main") != _tip ||
            repo.EnumerateFiles(_tip).Single() != _file) return false;
        PackBytes = length;
        using (var stream = repo.OpenBlob(_file.Id))
        {
            if (stream.Length != _read.Length) return false;
            stream.ReadExactly(_read);
            if (!_bytes.AsSpan().SequenceEqual(_read)) return false;
        }
        Directory.Delete(Target, true);
        Prepare();
        return true;
    }

    public void Dispose() => _root.Delete(true);
}
