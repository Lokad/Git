using System.Diagnostics;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// Keep fixture creation and the reusable result buffer outside the heap
// measurement. Each repository has its own files and a distinct main ID.
internal sealed class ResidentReferences(int count) : IDisposable
{
    private readonly List<ReaderFixture> _fixtures = new(count);
    private readonly Repository[] _readers = new Repository[count];
    private readonly ObjectId[] _expected = new ObjectId[count];
    private readonly ObjectId[] _output = new ObjectId[count];

    internal void Prepare(string label, bool sha256, bool smoke)
    {
        int names = smoke ? 10 : 10_000;
        for (int i = 0; i < count; i++)
        {
            var fixture = new ReaderFixture(sha256, true);
            _fixtures.Add(fixture);
            var tip = fixture.Commit(fixture.TipTreeId, fixture.TipId, 1701000000 + i, $"tip {i}\n");
            _expected[i] = ObjectId.Parse(tip);
            using var file = File.CreateText(Path.Combine(fixture.DirectoryPath, "packed-refs"));
            file.NewLine = "\n";
            file.WriteLine($"{tip} refs/heads/main");
            for (int j = 1; j < names; j++)
                file.WriteLine($"{fixture.TipId} refs/remotes/origin/feature{j:D6}");
        }

        // Initialize shared runtime buffers and the process handle counter
        // before taking either of the two full-collection heap samples.
        if (Repository.Open(_fixtures[0].DirectoryPath).FindReference("main")?.Id != _expected[0])
            throw new InvalidDataException("Incorrect warmup reference.");
        using var process = Process.GetCurrentProcess();
        int handles = smoke ? 0 : process.HandleCount;
        long baseline = smoke ? 0 : GC.GetTotalMemory(forceFullCollection: true);
        for (int i = 0; i < count; i++) _readers[i] = Repository.Open(_fixtures[i].DirectoryPath);
        if (!Check(Read())) throw new InvalidDataException("Incorrect initial references.");
        if (smoke) return;
        long retained = GC.GetTotalMemory(forceFullCollection: true) - baseline;
        process.Refresh();
        Console.WriteLine($"# {label} refs_each={names} retained_B={retained} handles={handles}/{process.HandleCount}");
        GC.KeepAlive(this);
    }

    internal ObjectId[] Read()
    {
        for (int i = 0; i < count; i++)
            _output[i] = _readers[i].FindReference("main")?.Id ?? throw new InvalidDataException("Lost main.");
        return _output;
    }

    internal bool Check(ObjectId[] result) => result.AsSpan().SequenceEqual(_expected);

    public void Dispose()
    {
        foreach (var fixture in _fixtures) fixture.Dispose();
    }
}
