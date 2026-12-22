using System.Diagnostics;

namespace Lokad.Git.Benchmarks;

internal static class SharedReaders
{
    // One barrier at the start of each worker's loop. Request times and
    // allocations belong to that thread. Elapsed throughput includes result
    // checks and scheduling but excludes thread creation and preflight.
    internal static void Run(string label, Workloads source, int workers, bool shared, bool same, int count, bool smoke)
    {
        var rows = source.StorageSeries(8, 512);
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
                var buffer = new byte[rows[0].Payload.Length];
                int stride = rows.Length / workers;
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
                    using var obj = reader.ReadObject(rows[slot].Id);
                    if (obj.Length != buffer.Length) throw new InvalidDataException("Incorrect blob length.");
                    obj.Content.ReadExactly(buffer);
                }

                void Verify(int slot)
                {
                    if (!buffer.AsSpan().SequenceEqual(rows[slot].Payload))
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
        double rate = ConcurrentStorage.ReportTimings(label, times);
        Console.WriteLine($"# {label} {rate:F2} reads/s");
    }
}
