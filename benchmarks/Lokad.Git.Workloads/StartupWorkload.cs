using System.Diagnostics;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal static class StartupWorkload
{
    // One production read in a fresh copy of the runner. Keep process
    // startup, harness JIT, result serialization and shutdown in elapsed time.
    internal static void Request(string path)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var repo = Repository.Open(path);
        var tip = repo.ReadCommit(repo.ResolveCommit("main"));
        using var stream = repo.OpenFile(tip.Id, new(ReaderFixture.FilePath));
        byte[] content = new byte[stream.Length];
        stream.ReadExactly(content);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        using var process = Process.GetCurrentProcess();
        Console.WriteLine($"{tip.Id},{Convert.ToHexString(content)},{bytes},{process.PeakWorkingSet64}");
    }

    internal static void Run(ReaderFixture fixture, int samples, bool smoke)
    {
        var info = new ProcessStartInfo(Environment.ProcessPath!)
        {
            UseShellExecute = false,
            RedirectStandardOutput = true
        };
        info.ArgumentList.Add(typeof(StartupWorkload).Assembly.Location);
        info.ArgumentList.Add("--startup-request");
        info.ArgumentList.Add(fixture.DirectoryPath);
        var expected = Convert.ToHexString(ReaderFixture.FileContent);
        var rows = new (double Ns, long Bytes, long Peak)[samples];
        for (int i = -3; i < (smoke ? 0 : samples); i++)
        {
            long start = smoke ? 0 : Stopwatch.GetTimestamp();
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Failed to start worker.");
            if (!process.WaitForExit(30000))
            {
                process.Kill(entireProcessTree: true);
                throw new TimeoutException("Startup worker timed out.");
            }
            double ns = smoke ? 0 : Stopwatch.GetElapsedTime(start).TotalNanoseconds;
            var parts = process.StandardOutput.ReadToEnd().Trim().Split(',');
            if (process.ExitCode != 0 || parts.Length != 4 || parts[0] != fixture.TipId || parts[1] != expected ||
                !long.TryParse(parts[2], out var bytes) || !long.TryParse(parts[3], out var peak))
                throw new InvalidDataException("Incorrect startup worker response.");
            if (i >= 0) rows[i] = (ns, bytes, peak);
            if (i == -1) Console.WriteLine("# verified startup");
        }
        if (smoke) return;
        for (int i = 0; i < samples; i++)
            Console.WriteLine($"startup,{i},{rows[i].Ns:F0},{rows[i].Bytes},,,,{rows[i].Peak}");
    }
}
