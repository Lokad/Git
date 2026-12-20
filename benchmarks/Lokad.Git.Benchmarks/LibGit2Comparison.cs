using System.Diagnostics;
using System.Text;
using System.Globalization;
using System.Runtime.InteropServices;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// Opt-in, Linux only. The production library and ordinary benchmarks never load libgit2.
internal static partial class LibGit2Comparison
{
    // Keep in sync with benchmarks/libgit2/reader.c.
    private enum Query { Open, Commit, Find, Diff, Walk, Blob, Release, Reference, Resolve, Endpoints,
        History, Range, Topological, Paths, MissingPath, Equal, RawSeries, Missing, FullDiff, ReleasePair, EndpointPair }

    [DllImport("lokad_git_bench")]
    private static extern int lokad_git_init(out int major, out int minor, out int patch);
    [DllImport("lokad_git_bench")]
    private static extern void lokad_git_shutdown();
    [DllImport("lokad_git_bench")]
    private static extern nint lokad_git_open(string directory);
    [DllImport("lokad_git_bench")]
    private static extern void lokad_git_close(nint repo);
    [DllImport("lokad_git_bench")]
    private static extern int lokad_git_run(nint warm, string directory, Query query, string tip, string previous,
        byte[] input, int limit, [Out] byte[] buffer, int capacity, int count);

    internal static int Run(string[] args)
    {
        var cases = Select(args);
        if (args.Contains("--list"))
        {
            foreach (var item in cases) Console.WriteLine(item.Label);
            return 0;
        }
        bool smoke = args.Contains("--smoke");
        if (!OperatingSystem.IsLinux()) throw new PlatformNotSupportedException();
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        if (lokad_git_init(out int major, out int minor, out int patch) != 0)
            throw new InvalidOperationException("Could not initialize libgit2.");
        try
        {
            Console.WriteLine($"# {RuntimeInformation.FrameworkDescription} vs libgit2 {major}.{minor}.{patch}");
            if (!smoke)
                Console.WriteLine("case,pair,first,lokad_git_count,libgit2_count,lokad_git_ns,libgit2_ns,lokad_git_B,ratio");

            Console.WriteLine($"# fixture v1, deterministic, {cases.Length} cases");
            var options = args.Contains("--full-verification") ? new RepositoryOptions { FullVerification = true } : null;
            if (options != null) Console.WriteLine("# Lokad.Git full verification");
            RunCases(cases, smoke, options);
            return 0;
        }
        finally { lokad_git_shutdown(); }
    }

    private static void Compare(Case item, string directory, ObjectId tip, ObjectId previous, bool smoke,
        RepositoryOptions? options, GitPath[]? paths = null, ObjectId[]? ids = null, string[]? cycle = null)
    {
        string label = item.Label;
        bool fresh = item.Fresh;
        var query = item.Query;
        string tipHex = tip.ToString(), baseHex = previous.ToString(), file = item.Argument;
        var path = file.Length == 0 ? default : new GitPath(file);
        if (query == Query.Resolve) file += "^{commit}";
        var input = query switch
        {
            Query.Paths => paths!.SelectMany(p => p.Bytes.ToArray().Append((byte)0)).ToArray(),
            Query.RawSeries => ids!.SelectMany(id => Convert.FromHexString(id.ToString())).ToArray(),
            _ => Encoding.UTF8.GetBytes(file + "\0")
        };
        int limit = query switch
        {
            Query.Paths => paths!.Length,
            Query.RawSeries => ids!.Length,
            _ => item.Limit
        };
        var warm = fresh ? null : Repository.Open(directory, options);
        var native = fresh ? 0 : lokad_git_open(directory);
        if (!fresh && native == 0) throw new InvalidOperationException($"libgit2 failed to open {label}.");
        try
        {
            byte[] buffer = new byte[item.Capacity];
            // The two readers calibrate independently. Keep each cursor across
            // batches so that even a batch of one visits all repositories.
            int managedIndex = 0, nativeIndex = 0;
            string Next(ref int index)
            {
                string current = cycle![index];
                if (++index == cycle.Length) index = 0;
                return current;
            }

            int Managed(int count)
            {
                int length = 0;
                for (int i = 0; i < count; i++)
                {
                    var repo = warm ?? Repository.Open(cycle == null ? directory : Next(ref managedIndex), options);
                    length = Execute(repo, item, tip, previous, path, buffer, paths, ids);
                }
                return length;
            }

            // Both managed invocation styles have exactly the same native workload.
            Query nativeQuery = query switch
            {
                Query.ReleasePair => Query.Release,
                Query.EndpointPair => Query.Endpoints,
                _ => query
            };
            int Native(int count)
            {
                if (cycle == null)
                    return lokad_git_run(native, directory, nativeQuery, tipHex, baseHex, input, limit, buffer, buffer.Length, count);
                int length = 0;
                for (int i = 0; i < count; i++)
                {
                    length = lokad_git_run(native, Next(ref nativeIndex), nativeQuery, tipHex, baseHex,
                        input, limit, buffer, buffer.Length, 1);
                    if (length < 0) break;
                }
                return length;
            }

            if (item.Fixture == Restored)
            {
                Directory.Delete(Path.Combine(directory, "refs", "heads"));
                Directory.Delete(Path.Combine(directory, "refs", "tags"));
            }

            if (item.Fixture is NoHeads or NoTags or Restored)
            {
                // Exercise both namespaces before timing even a fully qualified name.
                var prime = item with { Argument = "v1" };
                int length = Execute(warm!, prime, tip, previous, new GitPath("v1"), buffer, null, null);
                byte[] tag = buffer[..length];
                Array.Clear(buffer);
                if (length != 21 || lokad_git_run(native, directory, Query.Reference, tipHex, baseHex,
                        "v1\0"u8.ToArray(), limit, buffer, buffer.Length, 1) != length ||
                    !tag.AsSpan().SequenceEqual(buffer.AsSpan(0, length)))
                    throw new InvalidOperationException($"Warm-up tag mismatch for {label}.");
            }

            if (item.Fixture == Restored)
            {
                Directory.CreateDirectory(Path.Combine(directory, "refs", "heads"));
                Directory.CreateDirectory(Path.Combine(directory, "refs", "tags"));
            }

            int size = Managed(1);
            byte[] expected = buffer[..size];
            void Validate(int actual)
            {
                if (actual != size || !buffer.AsSpan(0, size).SequenceEqual(expected))
                    throw new InvalidOperationException($"Result mismatch for {label} ({actual} vs {size} bytes).");
            }
            Array.Fill(buffer, (byte)0xFF, 0, size);
            Validate(Native(1));
            for (int i = 1; i < (cycle?.Length ?? 1); i++)
            {
                Array.Fill(buffer, (byte)0xFF, 0, size);
                Validate(Managed(1));
                Array.Fill(buffer, (byte)0xFF, 0, size);
                Validate(Native(1));
            }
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
                Console.WriteLine($"{label},{pair},{(managedFirst ? "lokad_git" : "libgit2")},{managedCount},{nativeCount}," +
                    $"{managed.Nanoseconds:F3},{reference.Nanoseconds:F3},{managed.Bytes:F1}," +
                    $"{managed.Nanoseconds / reference.Nanoseconds:F5}");
            }
        }
        finally { if (native != 0) lokad_git_close(native); }
    }

    private readonly record struct Sample(double Nanoseconds, double Bytes);

    private static int Execute(Repository repo, Case item, ObjectId tip, ObjectId previous, GitPath path,
        byte[] buffer, GitPath[]? paths, ObjectId[]? ids)
    {
        var query = item.Query;
        string argument = item.Argument;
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
            case Query.History:
            case Query.Topological:
            case Query.Range:
                var commits = query == Query.Range ? repo.WalkRange(previous, tip) :
                    repo.WalkHistory(tip, query == Query.History ? GitHistoryOrder.Time : GitHistoryOrder.Topological);
                foreach (var value in commits.Take(item.Limit))
                    Id(value.Id);
                break;
            case Query.Paths:
                foreach (var name in paths!)
                    Id(repo.FindEntry(tip, name)!.Value.Id);
                break;
            case Query.MissingPath:
                if (repo.FindEntry(tip, path) != null) throw new InvalidDataException("Expected a path miss.");
                buffer[position++] = 0;
                break;
            case Query.Equal:
                Diff(tip, tip);
                break;
            case Query.RawSeries:
                foreach (var value in ids!)
                {
                    using var obj = repo.ReadObject(value);
                    obj.Content.ReadExactly(buffer.AsSpan(position, checked((int)obj.Length)));
                    position += (int)obj.Length;
                }
                break;
            case Query.Missing:
                try
                {
                    using var unexpected = repo.ReadObject(tip);
                    throw new InvalidDataException("Missing object was found.");
                }
                catch (GitObjectNotFoundException ex) when (ex.Id == tip) { buffer[position++] = 0; }
                break;
            case Query.Diff:
                Diff(previous, tip);
                break;
            case Query.FullDiff:
                foreach (var change in repo.Compare(previous, tip))
                {
                    Side(change.Before);
                    Side(change.After);
                }
                break;
            case Query.Walk:
                Walk(tip);
                break;
            case Query.Blob:
                Copy(repo.OpenBlob(tip));
                break;
            case Query.Reference:
                if (repo.FindReference(argument)?.Id is { } id)
                {
                    buffer[position++] = 1;
                    Id(id);
                }
                else buffer[position++] = 0;
                break;
            case Query.Resolve:
                Id(repo.ResolveCommit(argument));
                break;
            case Query.Endpoints:
            case Query.EndpointPair:
            case Query.Release:
            case Query.ReleasePair:
                var (release, head) = query is Query.ReleasePair or Query.EndpointPair
                    ? repo.ReadCommitPair("v1", "main")
                    : (repo.ReadCommit(repo.ResolveCommit("v1")), repo.ReadCommit(repo.ResolveCommit("main")));
                Commit(release);
                Commit(head);
                if (query is Query.Endpoints or Query.EndpointPair) break;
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

        void Side(GitTreeEntry? side)
        {
            System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(buffer.AsSpan(position), (ushort)(side?.Mode ?? 0));
            position += 2;
            if (side is not { } entry) return;
            Id(entry.Id);
            Append(entry.Path.Bytes);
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
