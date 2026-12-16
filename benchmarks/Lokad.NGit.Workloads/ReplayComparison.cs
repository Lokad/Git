using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Lokad.NGit.Fixtures;

namespace Lokad.NGit.Benchmarks;

// The C reader keeps its own caller-side version cache. Both readers receive
// the same ref and pack publications, outside the two request timers.
internal static class ReplayComparison
{
    [DllImport("ngitbench")]
    private static extern int ngit_init(out int major, out int minor, out int patch);
    [DllImport("ngitbench")]
    private static extern void ngit_shutdown();
    [DllImport("ngitbench")]
    private static extern nint ngit_open(string directory);
    [DllImport("ngitbench")]
    private static extern void ngit_close(nint repo);
    [DllImport("ngitbench")]
    private static extern nint ngit_versions();
    [DllImport("ngitbench")]
    private static extern void ngit_versions_free(nint versions);
    [DllImport("ngitbench")]
    private static extern int ngit_report(nint repo, nint versions, [Out] byte[] buffer, int capacity);

    internal static void Run(int seed, bool smoke, bool git, bool reverse)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        using var fixture = new ReaderFixture(false, false, empty: true);
        var source = new Workloads(fixture, seed: seed);
        var revisions = source.Releases(smoke ? 100 : 10000, smoke ? 2 : 8);
        var replay = new Workloads.Replay(source, revisions);
        if (ngit_init(out int major, out int minor, out int patch) != 0)
            throw new InvalidOperationException("Cannot initialize libgit2.");
        try
        {
            Console.WriteLine($"# replay v1 vs libgit2 {major}.{minor}.{patch}");
            if (!smoke) Console.WriteLine("pair,request,first,ngit_ns,libgit2_ns,ngit_B");
            for (int pair = -2; pair <= 11; pair++)
            {
                bool managedFirst = ((pair & 1) == 1) != reverse;
                var native = ngit_open(fixture.DirectoryPath);
                var cache = ngit_versions();
                var input = new byte[1024];
                var actual = new byte[1024];
                try
                {
                    if (native == 0 || cache == 0) throw new InvalidOperationException("Native setup failed.");
                    for (int i = 0; i < revisions.Length * 8; i++)
                    {
                        if (i % 8 == 0) replay.Publish(i / 8);
                        Array.Fill(input, (byte)0xff);
                        long start = 0, nativeTicks = 0;
                        int length = -1;
                        void Native()
                        {
                            start = Stopwatch.GetTimestamp();
                            length = ngit_report(native, cache, input, input.Length);
                            nativeTicks = Stopwatch.GetTimestamp() - start;
                        }

                        if (!managedFirst) Native();
                        long bytes = GC.GetAllocatedBytesForCurrentThread();
                        start = Stopwatch.GetTimestamp();
                        var result = replay.Read();
                        int used = Encode(result, actual);
                        long ticks = Stopwatch.GetTimestamp() - start;
                        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
                        if (managedFirst) Native();

                        replay.Check(i / 8, result, git && pair == -2 && i % 8 == 0);
                        if (length != used || !input.AsSpan(0, length).SequenceEqual(actual.AsSpan(0, used)))
                            throw new InvalidDataException($"Native report mismatch on request {i} ({length} vs {used} bytes).");
                        if (pair > 0)
                        {
                            double scale = 1e9 / Stopwatch.Frequency;
                            Console.WriteLine($"{pair},{i},{(managedFirst ? "ngit" : "libgit2")}," +
                                $"{ticks * scale:F1},{nativeTicks * scale:F1},{bytes}");
                        }
                    }
                }
                finally
                {
                    ngit_versions_free(cache);
                    ngit_close(native);
                }
                if (pair == -2) Console.WriteLine("# verified release-replay");
                if (smoke) return;
                if (pair < 11) replay.Reset();
            }
        }
        finally { ngit_shutdown(); }
    }

    private static int Encode(Workloads.Report report, byte[] buffer)
    {
        int position = 0;
        Id(report.Release);
        Id(report.Tip);
        Text(report.Description!);
        foreach (var (id, paths) in report.Changes)
        {
            buffer[position++] = 1;
            Id(id);
            foreach (var path in paths) Text(path);
            buffer[position++] = 0;
        }
        buffer[position++] = 0;
        Id(report.First);
        Text(report.Version);
        buffer[position++] = checked((byte)report.CacheCount);
        return position;

        void Id(ObjectId id)
        {
            id.CopyTo(buffer.AsSpan(position));
            position += 20;
        }

        void Text(string text)
        {
            position += Encoding.UTF8.GetBytes(text, buffer.AsSpan(position));
            buffer[position++] = 0;
        }
    }
}
