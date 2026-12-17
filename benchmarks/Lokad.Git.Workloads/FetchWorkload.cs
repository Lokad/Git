using System.Diagnostics;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal sealed class FetchWorkload : IDisposable
{
    private readonly ReaderFixture _source;
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-transfer-");
    private readonly GitIdentity _actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private readonly GitFetchOptions _options = new() { RefSpecs = ["+*:*"], WriteFetchHead = false, Prune = true };
    private readonly bool _first;
    private readonly bool _increment;
    private int _step;
    private Repository _repo;
    private ObjectId _tip;
    private long _bytes;

    internal FetchWorkload(string name, bool sha256)
    {
        _first = name == "fetch-first";
        _increment = name is "fetch-incremental" or "fetch-reader";
        _source = new ReaderFixture(sha256, false);
        _tip = ObjectId.Parse(_source.TipId);
        _repo = Create();
        if (!_first) _repo.Fetch("origin", _actor, _options);
        if (_increment) Advance();
    }

    private Repository Create()
    {
        var repo = Repository.Init(Path.Combine(_root.FullName, "copy"), new() { Bare = true, Format = _tip.Format });
        repo.AddRemote("origin", _source.DirectoryPath);
        return repo;
    }

    // Always use the same parent to keep graph size fixed as the mirror
    // accumulates packs. Each forced update contributes exactly one commit.
    private void Advance()
    {
        _step++;
        _tip = ObjectId.Parse(_source.Commit(_source.TipTreeId, _source.TipId, 1700000500 + _step, $"update {_step}\n"));
        File.WriteAllText(Path.Combine(_source.DirectoryPath, "refs/heads/main"), _tip + "\n");
    }

    internal GitFetchResult Fetch() => _repo.Fetch("origin", _actor, _options);

    internal bool Check(GitFetchResult result)
    {
        int count = _first ? _source.Objects.Count : _increment ? 1 : 0;
        if (result.ReceivedObjects != count || result.Updates.Count != (_first ? 3 : count) ||
            (count == 0) != (result.ReceivedBytes == 0) || _repo.Resolve("main") != _tip ||
            _repo.Resolve("v1") != ObjectId.Parse(_source.TagId)) return false;
        _bytes += result.ReceivedBytes;
        if (_increment) Advance();
        if (_first)
        {
            Directory.Delete(_repo.CommonDirectory, recursive: true);
            _repo = Create();
        }
        return true;
    }

    internal void Readers(int cycles, bool smoke)
    {
        for (int i = 0; i < 3; i++)
            if (!Check(Fetch())) throw new InvalidDataException("Incorrect fetch preflight.");
        Console.WriteLine("# verified fetch-reader");
        if (smoke) return;
        const int requests = 128;
        using var process = Process.GetCurrentProcess();
        using var gate = new Barrier(2);
        var times = new (double Nanoseconds, long Bytes)[cycles * requests];
        var writer = Task.Factory.StartNew(() =>
        {
            for (int i = 0; i < cycles; i++)
            {
                if (!gate.SignalAndWait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
                var result = Fetch();
                if (result.ReceivedObjects != 1) throw new InvalidDataException("Wrong incremental pack size.");
                if (!gate.SignalAndWait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        var before = (Handles: process.HandleCount, Memory: GC.GetTotalMemory(true));
        for (int i = 0; i < cycles; i++)
        {
            var previous = _repo.Resolve("main");
            if (!gate.SignalAndWait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
            for (int j = 0; j < requests; j++)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                var actual = _repo.ResolveCommit("main");
                times[i * requests + j] = (Stopwatch.GetElapsedTime(start).TotalNanoseconds,
                    GC.GetAllocatedBytesForCurrentThread() - bytes);
                if (actual != previous && actual != _tip) throw new InvalidDataException("Unexpected reader snapshot.");
            }
            if (!gate.SignalAndWait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
            if (_repo.ResolveCommit("main") != _tip) throw new InvalidDataException("Stale mirror.");
            Advance();
        }
        writer.GetAwaiter().GetResult();
        process.Refresh();
        var after = (Handles: process.HandleCount, Memory: GC.GetTotalMemory(true));
        Console.WriteLine($"# cycles={cycles} handles={before.Handles},{after.Handles} retained_B={before.Memory},{after.Memory}");
        for (int i = 0; i < times.Length; i++)
            Console.WriteLine($"fetch-reader,{i},{times[i].Nanoseconds:F0},{times[i].Bytes},,,,");
    }

    internal long Bytes => _bytes;

    public void Dispose()
    {
        _source.Dispose();
        _root.Delete(recursive: true);
    }
}
