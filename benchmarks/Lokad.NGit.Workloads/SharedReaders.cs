using System.Diagnostics;

namespace Lokad.NGit.Benchmarks;

internal static class SharedReaders
{
    // One barrier at the start of each worker's loop. Request times and
    // allocations belong to that thread. Elapsed throughput includes result
    // checks and scheduling but excludes thread creation and preflight.
    internal static void Run(string label, Workloads source, int workers, bool shared, bool same, int count, bool smoke)
    {
        var ids = source.Storage(8);
        var control = Repository.Open(source.DirectoryPath);
        var expected = ids.Select(id =>
        {
            using var obj = control.ReadObject(id);
            var buffer = new byte[2048];
            obj.Content.ReadExactly(buffer);
            return buffer;
        }).ToArray();
        Repository Open() => Repository.Open(source.DirectoryPath);
        var common = Open();
        using var start = new Barrier(workers);
        var times = new (long Begin, long End, long Bytes)[workers, count];
        var tasks = Enumerable.Range(0, workers).Select(worker => Task.Factory.StartNew(() =>
        {
            bool waiting = true;
            try
            {
                var reader = shared ? common : Open();
                var buffer = new byte[2048];
                int stride = ids.Length / workers;
                var requests = Enumerable.Range(0, count).Select(i => same ? 0 : worker * stride + i % stride).ToArray();
                foreach (int i in requests.Distinct())
                {
                    Read(i);
                    Verify(i);
                }
                if (smoke) return;
                waiting = false;
                start.SignalAndWait();
                for (int i = 0; i < count; i++)
                {
                    int slot = requests[i];
                    long bytes = GC.GetAllocatedBytesForCurrentThread();
                    long begin = Stopwatch.GetTimestamp();
                    Read(slot);
                    long end = Stopwatch.GetTimestamp();
                    times[worker, i] = (begin, end, GC.GetAllocatedBytesForCurrentThread() - bytes);
                    Verify(slot);
                }

                void Read(int slot)
                {
                    using var obj = reader.ReadObject(ids[slot]);
                    if (obj.Length != buffer.Length) throw new InvalidDataException("Incorrect blob length.");
                    obj.Content.ReadExactly(buffer);
                }

                void Verify(int slot)
                {
                    if (!buffer.AsSpan().SequenceEqual(expected[slot]))
                        throw new InvalidDataException("Incorrect concurrent read.");
                }
            }
            finally
            {
                if (waiting && !smoke) start.RemoveParticipant();
            }
        }, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray();
        Task.WaitAll(tasks);
        Console.WriteLine($"# verified {label}");
        if (smoke) return;
        long first = long.MaxValue, last = 0;
        for (int worker = 0; worker < workers; worker++)
        for (int i = 0; i < count; i++)
        {
            var (begin, end, bytes) = times[worker, i];
            first = Math.Min(first, begin);
            last = Math.Max(last, end);
            Console.WriteLine($"{label},{worker * count + i},{Stopwatch.GetElapsedTime(begin, end).TotalNanoseconds:F0},{bytes},,,,");
        }
        Console.WriteLine($"# {label} {count * workers / Stopwatch.GetElapsedTime(first, last).TotalSeconds:F2} reads/s");
    }
}
