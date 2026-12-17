using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// The C reader keeps its own caller-side version cache. Both readers receive
// the same ref and pack publications, outside the two request timers.
internal static class ReplayComparison
{
    [DllImport("lokad_git_bench")]
    private static extern int lokad_git_init(out int major, out int minor, out int patch);
    [DllImport("lokad_git_bench")]
    private static extern void lokad_git_shutdown();
    [DllImport("lokad_git_bench")]
    private static extern nint lokad_git_open(string directory);
    [DllImport("lokad_git_bench")]
    private static extern void lokad_git_close(nint repo);
    [DllImport("lokad_git_bench")]
    private static extern nint lokad_git_versions();
    [DllImport("lokad_git_bench")]
    private static extern void lokad_git_versions_free(nint versions);
    [DllImport("lokad_git_bench")]
    private static extern int lokad_git_report(nint repo, nint versions, [Out] byte[] buffer, int capacity);

    internal static void Run(int seed, bool smoke, bool git, bool reverse)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        using var fixture = new ReaderFixture(false, false, empty: true);
        var source = new Workloads(fixture, seed: seed);
        var revisions = source.Releases(smoke ? 100 : 10000, smoke ? 2 : 8);
        var replay = new Workloads.Replay(source, revisions);
        if (lokad_git_init(out int major, out int minor, out int patch) != 0)
            throw new InvalidOperationException("Cannot initialize libgit2.");
        try
        {
            Console.WriteLine($"# replay v1 vs libgit2 {major}.{minor}.{patch}");
            if (!smoke) Console.WriteLine("pair,request,first,lokad_git_ns,libgit2_ns,lokad_git_B");
            for (int pair = -2; pair <= 11; pair++)
            {
                bool managedFirst = ((pair & 1) == 1) != reverse;
                var native = lokad_git_open(fixture.DirectoryPath);
                var cache = lokad_git_versions();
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
                            length = lokad_git_report(native, cache, input, input.Length);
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
                            Console.WriteLine($"{pair},{i},{(managedFirst ? "lokad_git" : "libgit2")}," +
                                $"{ticks * scale:F1},{nativeTicks * scale:F1},{bytes}");
                        }
                    }
                }
                finally
                {
                    lokad_git_versions_free(cache);
                    lokad_git_close(native);
                }
                if (pair == -2) Console.WriteLine("# verified release-replay");
                if (smoke) return;
                if (pair < 11) replay.Reset();
            }
        }
        finally { lokad_git_shutdown(); }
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
