using System.Diagnostics;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal static class ConcurrentStorage
{
    internal static void PublishPackedRefs(string path, byte[] bytes, DateTime stamp)
    {
        using var file = new GitLockFile(path);
        file.Content.Write(bytes);
        file.Prepare(durable: false);
        File.SetLastWriteTimeUtc(file.Path, stamp);
        file.Commit(overwrite: true);
    }

    internal static void PackedRefs(bool sha256, int cycles, bool smoke)
    {
        using var fixture = new ReaderFixture(sha256, true);
        int n = smoke ? 10 : 10_000;
        string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
        DateTime stamp = File.GetLastWriteTimeUtc(path);
        string suffix = " refs/heads/main\n" + string.Concat(Enumerable.Range(1, n - 1)
            .Select(i => $"{fixture.TipId} refs/remotes/origin/feature{i:D6}\n"));
        var versions = new[] { fixture.FirstCommitId, fixture.TaggedCommitId }.Select(ObjectId.Parse).ToArray();
        var bytes = versions.Select(id => Encoding.ASCII.GetBytes(id + suffix)).ToArray();
        void Publish(int cycle) => PublishPackedRefs(path, bytes[cycle & 1], stamp);
        Publish(0);
        var repo = Repository.Open(fixture.DirectoryPath);
        ObjectId Read(int _) => repo.FindReference("main")?.Id ?? throw new InvalidDataException("Lost main.");
        if (Read(0) != versions[0]) throw new InvalidDataException("Unexpected initial tip.");
        Race("concurrent-refs", cycles, smoke, Publish, Read,
            (_, id) => id == versions[0] || id == versions[1], i => Read(0) == versions[i & 1]);
    }

    internal static void Repack(ReaderFixture fixture, Workloads input, int cycles, bool smoke)
    {
        var ids = input.Graph(smoke ? 20 : 1000, merges: true);
        var writer = Repository.Open(fixture.DirectoryPath);
        var reader = Repository.Open(fixture.DirectoryPath);
        var tree = writer.ReadCommit(ids[^1]).TreeId;
        ObjectId extra = default;
        void Publish(int cycle)
        {
            extra = ObjectId.Parse(fixture.Commit(tree.ToString(), ids[^1].ToString(), 1701000000 + cycle, $"new {cycle}"));
            var result = writer.Repack();
            if (result.RetiredPacks != 1 || result.PackedObjects != 3 * ids.Length + cycle || result.PrunedObjects != 0)
                throw new InvalidDataException("Unexpected repack inventory.");
        }
        ObjectId Read(int i)
        {
            using var obj = reader.ReadObject(ids[i % ids.Length]);
            if (obj.Kind != GitObjectKind.Commit) throw new InvalidDataException("Unexpected object kind.");
            return obj.Id;
        }
        foreach (var id in ids)
            using (reader.ReadObject(id)) { }
        Race("concurrent-repack", cycles, smoke, Publish, Read, (i, id) => id == ids[i % ids.Length], _ =>
            reader.ReadCommit(extra).Parents.Single() == ids[^1] &&
            reader.WalkHistory(ids[^1]).Select(c => c.Id).SequenceEqual(ids.Reverse()));
    }

    // One writer and one reader released together at each barrier. A failed
    // participant cancels its peer so it cannot leave a waiting worker.
    private static void Race(string name, int cycles, bool smoke, Action<int> publish, Func<int, ObjectId> read,
        Func<int, ObjectId, bool> valid, Func<int, bool> after)
    {
        const int batch = 128;
        using var process = Process.GetCurrentProcess();
        using var barrier = new Barrier(2);
        using var stop = new CancellationTokenSource();
        var times = new (double Ns, long Bytes)[smoke ? 0 : checked(batch * cycles)];
        int total = 3 + (smoke ? 0 : cycles);
        void Wait()
        {
            if (!barrier.SignalAndWait(TimeSpan.FromSeconds(60), stop.Token)) throw new TimeoutException();
        }
        var writer = Task.Factory.StartNew(() =>
        {
            try
            {
                for (int i = 1; i <= total; i++)
                {
                    Wait();
                    publish(i);
                    Wait();
                }
            }
            catch (OperationCanceledException e) when (e.CancellationToken == stop.Token)
            {
                // The reader failed. Preserve its exception when joining.
            }
            catch { stop.Cancel(); throw; }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
        int before = 0, last = 0;
        try
        {
            for (int cycle = 1; cycle <= total; cycle++)
            {
                Wait();
                for (int j = 0; j < batch; j++)
                {
                    int i = (cycle - 1) * batch + j;
                    ObjectId value;
                    if (cycle <= 3) value = read(i);
                    else
                    {
                        long bytes = GC.GetAllocatedBytesForCurrentThread();
                        long start = Stopwatch.GetTimestamp();
                        value = read(i);
                        times[i - 3 * batch] = (Stopwatch.GetElapsedTime(start).TotalNanoseconds,
                            GC.GetAllocatedBytesForCurrentThread() - bytes);
                    }
                    if (!valid(i, value)) throw new InvalidDataException("Unexpected concurrent result.");
                }
                Wait();
                if (!after(cycle)) throw new InvalidDataException("Stale read after publication.");
                if (cycle == 3)
                {
                    Console.WriteLine($"# verified {name}");
                    process.Refresh();
                    before = process.HandleCount;
                }
            }
            process.Refresh();
            last = process.HandleCount;
        }
        catch (OperationCanceledException e) when (e.CancellationToken == stop.Token)
        {
            // The writer failed. Joining it below reports the original error.
        }
        finally
        {
            stop.Cancel();
            writer.GetAwaiter().GetResult();
        }
        if (smoke) return;
        Console.WriteLine($"# {name} handles={before}/{last} peak_B={process.PeakWorkingSet64}");
        for (int i = 0; i < times.Length; i++)
            Console.WriteLine($"{name},{i},{times[i].Ns:F0},{times[i].Bytes},,,,");
    }

    internal static void Cancel(Workloads input, int samples, bool smoke)
    {
        var data = input.BinaryFile(smoke ? (1 << 20) + 1 : 2 << 20);
        var reader = Repository.Open(input.DirectoryPath);
        void Read(byte[] buffer, CancellationToken token)
        {
            using var obj = reader.ReadObject(data.Entry.Id, token);
            if (obj.Content is not FileStream || obj.Length != buffer.Length)
                throw new InvalidDataException("Expected a complete file-backed snapshot.");
            obj.Content.ReadExactly(buffer);
            if (!buffer.AsSpan().SequenceEqual(data.Bytes)) throw new InvalidDataException("Incorrect spill contents.");
        }

        var output = new byte[data.Bytes.Length];
        var cancelled = new CancellationToken(true);
        for (int i = 0; i < 3; i++)
        {
            Read(output, default);
            try
            {
                Read(output, cancelled);
                throw new InvalidDataException("Expected cancellation.");
            }
            catch (OperationCanceledException ex) when (ex.CancellationToken == cancelled) { }
        }
        Console.WriteLine("# verified concurrent-cancel");
        if (smoke) return;

        // Keep three readers busy while the controller cancels a fourth.
        // Completion can win the race. Check its bytes and count it separately.
        using var stop = new CancellationTokenSource();
        using var ready = new CountdownEvent(3);
        var workers = Enumerable.Range(0, 3).Select(_ => Task.Factory.StartNew(() =>
        {
            try
            {
                byte[] buffer = new byte[data.Bytes.Length];
                Read(buffer, default);
                ready.Signal();
                int reads = 0;
                while (!stop.IsCancellationRequested)
                {
                    Read(buffer, default);
                    reads++;
                }
                return reads;
            }
            catch { stop.Cancel(); throw; }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        var times = new List<(double Ns, long Bytes)>(samples);
        try
        {
            ready.Wait(stop.Token);
            for (int i = 0; i < samples + 3; i++)
            {
                using var source = new CancellationTokenSource();
                using var started = new ManualResetEventSlim();
                var request = Task.Run(() =>
                {
                    long bytes = GC.GetAllocatedBytesForCurrentThread();
                    started.Set();
                    try
                    {
                        Read(output, source.Token);
                        return (0L, 0L);
                    }
                    catch (OperationCanceledException ex) when (ex.CancellationToken == source.Token)
                    {
                        return (Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread() - bytes);
                    }
                });
                started.Wait();
                Thread.Sleep(1);
                long begin = Stopwatch.GetTimestamp();
                source.Cancel();
                var (end, allocated) = request.GetAwaiter().GetResult();
                if (i >= 3 && end != 0)
                    times.Add((Stopwatch.GetElapsedTime(begin, end).TotalNanoseconds, allocated));
            }
        }
        finally
        {
            stop.Cancel();
            Task.WaitAll(workers);
        }
        Read(output, default);
        Console.WriteLine($"# concurrent-cancel cancelled={times.Count} completed={samples - times.Count} " +
            $"background_reads={workers.Sum(w => w.Result)}");
        for (int i = 0; i < times.Count; i++)
            Console.WriteLine($"concurrent-cancel,{i},{times[i].Ns:F0},{times[i].Bytes},,,,");
    }

    internal static void Spill(string label, ReaderFixture fixture, ObjectId id, byte[] expected, int samples, bool smoke)
    {
        const int workers = 4;
        var repo = Repository.Open(fixture.DirectoryPath);
        using var process = Process.GetCurrentProcess();
        using var start = new Barrier(workers);
        var times = new (long Begin, long End, long Bytes)[workers, smoke ? 0 : samples];
        var tasks = Enumerable.Range(0, workers).Select(w => Task.Factory.StartNew(() =>
        {
            byte[] output = new byte[expected.Length];
            void Read()
            {
                using var obj = repo.ReadObject(id);
                if (obj.Content is not FileStream || obj.Length != output.Length)
                    throw new InvalidDataException("Expected a complete file-backed snapshot.");
                obj.Content.ReadExactly(output);
            }
            void Check()
            {
                if (!expected.AsSpan().SequenceEqual(output)) throw new InvalidDataException("Incorrect spill contents.");
            }
            for (int i = 0; i < 3; i++)
            {
                Read();
                Check();
            }
            if (smoke) return;
            if (!start.SignalAndWait(TimeSpan.FromSeconds(30))) throw new TimeoutException();
            for (int i = 0; i < samples; i++)
            {
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                long begin = Stopwatch.GetTimestamp();
                Read();
                times[w, i] = (begin, Stopwatch.GetTimestamp(), GC.GetAllocatedBytesForCurrentThread() - bytes);
                Check();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Task.WaitAll(tasks);
        Console.WriteLine($"# verified {label}");
        if (smoke) return;
        double rate = ReportTimings(label, times) * expected.Length / (1 << 20);
        Console.WriteLine($"# {label} MiB/s={rate:F2} peak_B={process.PeakWorkingSet64}");
    }

    internal static double ReportTimings(string label, (long Begin, long End, long Bytes)[,] times)
    {
        int workers = times.GetLength(0), samples = times.GetLength(1);
        long first = long.MaxValue, last = 0;
        for (int w = 0; w < workers; w++)
        for (int i = 0; i < samples; i++)
        {
            var (begin, end, bytes) = times[w, i];
            first = Math.Min(first, begin);
            last = Math.Max(last, end);
            Console.WriteLine($"{label},{w * samples + i},{Stopwatch.GetElapsedTime(begin, end).TotalNanoseconds:F0},{bytes},,,,");
        }
        return times.Length / Stopwatch.GetElapsedTime(first, last).TotalSeconds;
    }
}
