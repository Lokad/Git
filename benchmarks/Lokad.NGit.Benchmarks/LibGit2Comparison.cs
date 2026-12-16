using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Lokad.NGit.Fixtures;

namespace Lokad.NGit.Benchmarks;

// Opt-in, Linux only. The production library and ordinary benchmarks never load libgit2.
internal static class LibGit2Comparison
{
    // Keep in sync with benchmarks/libgit2/reader.c.
    private enum Query { Open, Commit, Find, Diff, Walk, Blob, Release, ReleasePair }

    [DllImport("ngitbench")]
    private static extern int ngit_init(out int major, out int minor, out int patch);
    [DllImport("ngitbench")]
    private static extern void ngit_shutdown();
    [DllImport("ngitbench")]
    private static extern nint ngit_open(string directory);
    [DllImport("ngitbench")]
    private static extern void ngit_close(nint repo);
    [DllImport("ngitbench")]
    private static extern int ngit_run(nint warm, string directory, Query query, string tip, string previous,
        string path, [Out] byte[] buffer, int capacity, int count);

    internal static int Run(bool smoke)
    {
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (ngit_init(out int major, out int minor, out int patch) != 0)
            throw new InvalidOperationException("Could not initialize libgit2.");
        try
        {
            Console.WriteLine($"# {RuntimeInformation.FrameworkDescription} vs libgit2 {major}.{minor}.{patch}");
            if (!smoke)
                Console.WriteLine("case,pair,first,ngit_count,libgit2_count,ngit_ns,libgit2_ns,ngit_B,ratio");

            foreach (bool packed in new[] { false, true })
            {
                var reader = new ReaderBenchmarks { Packed = packed };
                try
                {
                    reader.Setup();
                    string layout = packed ? "packed" : "loose";
                    var path = new GitPath(ReaderFixture.FilePath);
                    void Check(Query query, bool fresh = false) =>
                        Compare(layout, reader.DirectoryPath, reader.Tip, reader.Tagged, path, query, fresh, smoke);

                    Check(Query.Open, fresh: true);
                    Check(Query.Commit);
                    Check(Query.Diff);
                    Check(Query.Release);
                    Check(Query.Release, fresh: true);
                    Check(Query.ReleasePair);
                    Check(Query.ReleasePair, fresh: true);
                }
                finally { reader.Cleanup(); }
            }

            var history = new HistoryBenchmarks();
            try
            {
                history.Setup();
                foreach (bool fresh in new[] { false, true })
                {
                    void Check(string name, Query query, GitPath path = default) =>
                        Compare(name, history.DirectoryPath, history.Tip, history.Previous, path, query, fresh, smoke);

                    Check("history", Query.Walk);
                    Check("wide", Query.Find, history.Wide);
                    Check("deep", Query.Find, history.Deep);
                    Check("history", Query.Diff);
                }
            }
            finally { history.Cleanup(); }

            foreach (var layout in Enum.GetValues<BlobLayout>())
            {
                var blob = new BlobStreamBenchmarks { Layout = layout };
                try
                {
                    blob.Setup();
                    Compare(layout.ToString(), blob.DirectoryPath, blob.Id, blob.Id, default, Query.Blob, false, smoke);
                    if (layout is BlobLayout.Delta32x4KiB or BlobLayout.Packed4KiB)
                        Compare(layout.ToString(), blob.DirectoryPath, blob.Id, blob.Id, default, Query.Blob, true, smoke);
                }
                finally { blob.Cleanup(); }
            }
            return 0;
        }
        finally { ngit_shutdown(); }
    }

    private static void Compare(string name, string directory, ObjectId tip, ObjectId previous,
        GitPath path, Query query, bool fresh, bool smoke)
    {
        string label = $"{name}-{query}-{(fresh ? "fresh" : "warm")}";
        string tipHex = tip.ToString(), baseHex = previous.ToString(), file = path.ToString();
        var warm = fresh ? null : Repository.Open(directory);
        var native = fresh ? 0 : ngit_open(directory);
        if (!fresh && native == 0) throw new InvalidOperationException($"libgit2 failed to open {label}.");
        try
        {
            byte[] buffer = new byte[query == Query.Blob ? 8 * 1024 * 1024 : 32 * 1024];
            int Managed(int count)
            {
                int length = 0;
                for (int i = 0; i < count; i++)
                    length = Execute(warm ?? Repository.Open(directory), query, tip, previous, path, buffer);
                return length;
            }

            // Both managed invocation styles have exactly the same native workload.
            Query nativeQuery = query == Query.ReleasePair ? Query.Release : query;
            int Native(int count) =>
                ngit_run(native, directory, nativeQuery, tipHex, baseHex, file, buffer, buffer.Length, count);

            int size = Managed(1);
            if (size == 0) throw new InvalidOperationException($"Empty result for {label}.");
            byte[] expected = buffer[..size];
            void Validate(int actual)
            {
                if (actual != size || !buffer.AsSpan(0, size).SequenceEqual(expected))
                    throw new InvalidOperationException($"Result mismatch for {label} ({actual} vs {size} bytes).");
            }
            Array.Fill(buffer, (byte)0xFF, 0, size);
            Validate(Native(1));
            Console.WriteLine($"# verified {label} ({size} bytes)");
            if (smoke) return;

            Sample Measure(Func<int, int> run, int count)
            {
                Array.Fill(buffer, (byte)0xFF, 0, size);
                long allocated = GC.GetAllocatedBytesForCurrentThread();
                long start = Stopwatch.GetTimestamp();
                int actual = run(count);
                double ns = Stopwatch.GetElapsedTime(start).TotalNanoseconds;
                long bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
                Validate(actual);
                return new Sample(ns / count, (double)bytes / count);
            }

            int WarmUp(Func<int, int> run)
            {
                int count = 1;
                while (Measure(run, count).Nanoseconds * count < 30_000_000)
                    count *= 2;
                count = Math.Max(1, (int)Math.Round(120_000_000 / Measure(run, count).Nanoseconds));
                for (int i = 0; i < 3; i++)
                    Measure(run, count);
                return count;
            }

            int managedCount = WarmUp(Managed), nativeCount = WarmUp(Native);
            for (int pair = 1; pair <= 11; pair++)
            {
                bool managedFirst = pair % 2 == 1;
                Sample managed = default;
                if (managedFirst) managed = Measure(Managed, managedCount);
                var reference = Measure(Native, nativeCount);
                if (!managedFirst) managed = Measure(Managed, managedCount);
                Console.WriteLine($"{label},{pair},{(managedFirst ? "ngit" : "libgit2")},{managedCount},{nativeCount}," +
                    $"{managed.Nanoseconds:F3},{reference.Nanoseconds:F3},{managed.Bytes:F1}," +
                    $"{managed.Nanoseconds / reference.Nanoseconds:F5}");
            }
        }
        finally { if (native != 0) ngit_close(native); }
    }

    private readonly record struct Sample(double Nanoseconds, double Bytes);

    private static int Execute(Repository repo, Query query, ObjectId tip, ObjectId previous, GitPath path, byte[] buffer)
    {
        int position = 0;
        switch (query)
        {
            case Query.Open:
                buffer[position++] = repo.IsBare ? (byte)1 : (byte)0;
                break;
            case Query.Commit:
                Commit(repo.ReadCommit(tip));
                break;
            case Query.Find:
                Id(repo.FindEntry(tip, path)!.Value.Id);
                break;
            case Query.Diff:
                Diff(previous, tip);
                break;
            case Query.Walk:
                Walk(tip);
                break;
            case Query.Blob:
                Copy(repo.OpenBlob(tip));
                break;
            case Query.Release:
            case Query.ReleasePair:
                var (release, head) = query == Query.ReleasePair
                    ? repo.ReadCommitPair("v1", "main")
                    : (repo.ReadCommit(repo.ResolveCommit("v1")), repo.ReadCommit(repo.ResolveCommit("main")));
                Commit(release);
                Commit(head);
                Copy(repo.OpenFile(head.Id, path));
                Diff(release.Id, head.Id);
                Walk(head.Id);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(query));
        }
        return position;

        void Id(ObjectId id)
        {
            id.CopyTo(buffer.AsSpan(position));
            position += 20;
        }

        void Commit(GitCommit commit)
        {
            Id(commit.Id);
            Id(commit.TreeId);
            Append(commit.RawMessage.Span);
        }

        void Append(ReadOnlySpan<byte> text)
        {
            text.CopyTo(buffer.AsSpan(position));
            position += text.Length;
            buffer[position++] = 0;
        }

        void Walk(ObjectId start)
        {
            foreach (var commit in repo.WalkFirstParent(start, int.MaxValue))
                Id(commit.Id);
        }

        void Diff(ObjectId before, ObjectId after)
        {
            foreach (var change in repo.Compare(before, after))
                Append(change.Path.Bytes);
        }

        void Copy(Stream stream)
        {
            using (stream)
            {
                int length = checked((int)stream.Length);
                stream.ReadExactly(buffer.AsSpan(position, length));
                position += length;
            }
        }
    }
}
