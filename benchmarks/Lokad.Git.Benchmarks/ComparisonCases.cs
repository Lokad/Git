using System.IO.Enumeration;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal static partial class LibGit2Comparison
{
    private const string NestedPresent = "refs10000-nested-present";
    private const string LongPresent = "refs10000-long-present";
    private static readonly string DeepTag = new string('s', 113) + "/" + string.Concat(Enumerable.Repeat("x/", 63)) + "v1";

    private sealed record Case(string Suite, string Fixture, string Name, Query Query,
        bool Fresh = false, string Argument = "", int Capacity = 32768, int Limit = int.MaxValue)
    {
        internal string Label => $"{Name}-{Query}-{(Fresh ? "fresh" : "warm")}";
    }

    private static IEnumerable<Case> Cases()
    {
        foreach (string layout in new[] { "loose", "packed" })
        {
            yield return new("baseline", layout, layout, Query.Open, true);
            yield return new("baseline", layout, layout, Query.Commit);
            yield return new("baseline", layout, layout, Query.Diff);
            foreach (var query in new[] { Query.Release, Query.ReleasePair })
                foreach (bool fresh in new[] { false, true })
                    yield return new("baseline", layout, layout, query, fresh, ReaderFixture.FilePath);
        }
        foreach (bool fresh in new[] { false, true })
        {
            yield return new("baseline", "history", "history", Query.Walk, fresh);
            yield return new("baseline", "history", "wide", Query.Find, fresh, "wide/file0999");
            yield return new("baseline", "history", "deep", Query.Find, fresh, string.Concat(Enumerable.Repeat("dir/", 32)) + "target");
            yield return new("baseline", "history", "history", Query.Diff, fresh);
        }
        foreach (var layout in Enum.GetValues<BlobLayout>())
        {
            yield return new("baseline", layout.ToString(), layout.ToString(), Query.Blob, Capacity: 8 << 20);
            if (layout is BlobLayout.Delta32x4KiB or BlobLayout.Packed4KiB)
                yield return new("baseline", layout.ToString(), layout.ToString(), Query.Blob, true, Capacity: 8 << 20);
        }

        foreach (var layout in GitLayouts.Layouts)
            yield return new("repack", layout, layout, Query.Walk, true);
        foreach (var layout in RangePacks.Layouts.Append("standard"))
            yield return new("repack", "compression-" + layout, "compression-" + layout, Query.Range, true);

        foreach (string layout in new[] { "refs10", "refs10000" })
        {
            yield return new("refs", layout, layout, Query.Open, true);
            yield return new("refs", layout, layout + "-branch", Query.Reference, Argument: "main");
            yield return new("refs", layout, layout, Query.EndpointPair);
        }
        const string refs = "refs10000";
        yield return new("refs", refs, refs + "-full-tag", Query.Reference, true, "refs/tags/v1");
        yield return new("refs", refs, refs + "-full-tag", Query.Reference, Argument: "refs/tags/v1");
        yield return new("refs", refs, refs + "-tag", Query.Reference, Argument: "v1");
        yield return new("refs", refs, refs + "-override", Query.Reference, Argument: "topic");
        yield return new("refs", refs, refs + "-miss", Query.Reference, Argument: "absent");
        yield return new("refs", refs, refs + "-tag", Query.Resolve, Argument: "v1");
        yield return new("refs", refs, refs, Query.EndpointPair, true);
        yield return new("refs", refs, refs, Query.Endpoints);
        yield return new("refs", NestedPresent, NestedPresent + "-tag", Query.Reference, Argument: "release/2026/v1");
        yield return new("refs", NestedPresent, NestedPresent + "-remote", Query.Reference, Argument: "origin/feature000123");
        yield return new("refs", LongPresent, LongPresent + "-64-full-tag", Query.Reference, Argument: "refs/tags/" + DeepTag);

        foreach (string order in Workloads.RangeLayouts)
            yield return new("graph", "order-" + order, "order-" + order, Query.Range, true);
        foreach (int depth in Workloads.RangeDepths)
        {
            if (depth == 10000) continue; // Also measured with the full graph below.
            string layout = $"merge{depth}";
            yield return new("graph", layout, layout, Query.Range, true);
        }
        foreach (var layout in new[] { "linear10000", "merge10000" })
        {
            yield return new("graph", layout, layout, Query.History, true, Capacity: 200000);
            yield return new("graph", layout, layout + "-100", Query.History, true, Limit: 100);
            yield return new("graph", layout, layout, Query.Range, true);
            if (layout == "merge10000")
                yield return new("graph", layout, layout, Query.Topological, true, Capacity: 200000);
        }
        foreach (var layout in new[] { "packs1", "packs8", "packs64" })
        {
            yield return new("storage", layout, layout, Query.RawSeries, Capacity: 64 * 2048);
            yield return new("storage", layout, layout, Query.Missing);
        }
        foreach (var blob in BlobCase.Cases)
        {
            yield return new("blobs", blob.Name, blob.Name, Query.RawSeries, Capacity: blob.Size);
            if (blob.Depth > 0 && blob.Size <= 65536)
                yield return new("blobs", blob.Name, blob.Name, Query.Blob, true, Capacity: blob.Size);
        }
        const string tree = "tree10000";
        yield return new("trees", tree, tree + "-first", Query.Find, true, "file00000.txt");
        yield return new("trees", tree, tree + "-last", Query.Find, true, "file09999.txt");
        yield return new("trees", tree, tree, Query.MissingPath, Argument: "file09999.zz");
        yield return new("trees", tree, tree + "-3000", Query.Paths, Capacity: 3000 * 20);
        yield return new("trees", tree, tree + "-scattered", Query.Diff);
        yield return new("trees", tree, tree + "-equal", Query.Equal);
        yield return new("trees", "replace10000", "replace10000", Query.FullDiff, Capacity: 1 << 20);
    }

    private static Case[] Select(string[] args)
    {
        string suite = "baseline";
        string[] patterns = ["*"];
        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--suite" when i + 1 < args.Length: suite = args[++i]; break;
                case "--filter" when i + 1 < args.Length: patterns = args[++i].Split(','); break;
                case "--smoke" or "--list" or "--reverse" or "--full-verification": break;
                default: throw new ArgumentException($"Unknown or incomplete comparison option {args[i]}.");
            }
        }
        var cases = Cases().Where(c => (suite == "all" || suite == c.Suite) &&
            patterns.Any(p => FileSystemName.MatchesSimpleExpression(p, c.Label, ignoreCase: false))).ToArray();
        if (cases.Length == 0) throw new ArgumentException("No comparison cases matched.");
        if (cases.Select(c => c.Label).Distinct().Count() != cases.Length)
            throw new InvalidOperationException("Duplicate case name.");
        if (args.Contains("--reverse")) Array.Reverse(cases);
        return cases;
    }

    private static void RunCases(Case[] cases, bool smoke, RepositoryOptions? options)
    {
        HistoryBenchmarks? history = null;
        var packNames = new HashSet<string>();
        try
        {
            foreach (var group in cases.GroupBy(c => c.Fixture))
            {
                void Check(string directory, ObjectId tip, ObjectId previous)
                {
                    foreach (var item in group) Compare(item, directory, tip, previous, smoke, options);
                }

                switch (group.First().Suite)
                {
                    case "blobs":
                        using (var fixture = new ReaderFixture(false, false, empty: true))
                        {
                            var (id, bytes) = BlobCase.Cases.Single(b => b.Name == group.Key).Prepare(fixture);
                            foreach (var item in group)
                                Compare(item with { Capacity = bytes.Length }, fixture.DirectoryPath, id, id, smoke, options, ids: [id]);
                        }
                        break;
                    case "graph":
                    case "trees":
                    case "storage":
                        using (var fixture = new ReaderFixture(false, false, empty: true))
                        {
                            var workloads = new Workloads(fixture);
                            if (group.Key == "tree10000")
                            {
                                var tree = workloads.DirectoryTree(10000, 3000);
                                foreach (var item in group)
                                    Compare(item, workloads.DirectoryPath, tree.Tip, tree.Previous, smoke, options, tree.Paths);
                            }
                            else if (group.Key == "replace10000")
                            {
                                var replacement = workloads.Replacement(10000);
                                Check(workloads.DirectoryPath, replacement.Tip, replacement.Previous);
                            }
                            else if (group.Key.StartsWith("packs", StringComparison.Ordinal))
                            {
                                var ids = workloads.Storage(int.Parse(group.Key.AsSpan(5)));
                                var missing = ObjectId.Parse(new string('1', 40));
                                foreach (var item in group)
                                    Compare(item, workloads.DirectoryPath, missing, ids[0], smoke, options, ids: ids);
                            }
                            else if (group.Key.StartsWith("order-", StringComparison.Ordinal))
                            {
                                var commits = workloads.RangeByLayout(10000, group.Key["order-".Length..]);
                                Check(workloads.DirectoryPath, commits[^1], commits[^101]);
                            }
                            else
                            {
                                bool merges = group.Key.StartsWith("merge", StringComparison.Ordinal);
                                int count = merges ? int.Parse(group.Key.AsSpan("merge".Length)) : 10000;
                                var commits = workloads.Graph(count, merges);
                                Check(workloads.DirectoryPath, commits[^1], commits[^101]);
                            }
                        }
                        break;
                    case "refs":
                        using (var fixture = new ReaderFixture(false, true))
                        {
                            PrepareRefs(fixture, group.Key);
                            Check(fixture.DirectoryPath, ObjectId.Parse(fixture.TipId), ObjectId.Parse(fixture.TaggedCommitId));
                        }
                        break;
                    case "repack" when group.Key.StartsWith("compression-", StringComparison.Ordinal):
                        using (var fixture = new ReaderFixture(false, false, empty: true))
                        {
                            string layout = group.Key["compression-".Length..];
                            var ids = RangePacks.Prepare(new Workloads(fixture), false, layout, false,
                                Environment.GetEnvironmentVariable("LOKAD_GIT_RANGE_PACKS"));
                            string directory = fixture.DirectoryPath;
                            var answer = GitCli.RunAsync(directory, "rev-list", $"{ids[^101]}..{ids[^1]}")
                                .GetAwaiter().GetResult();
                            string expected = string.Join("\n", ids.TakeLast(100).Reverse()) + "\n";
                            if (!answer.AsSpan().SequenceEqual(System.Text.Encoding.ASCII.GetBytes(expected)))
                                throw new InvalidDataException("Unexpected Git range on the repacked graph.");
                            Check(directory, ids[^1], ids[^101]);
                        }
                        break;
                    case "repack":
                    case "baseline" when group.Key == "history":
                        if (history is null)
                        {
                            history = new HistoryBenchmarks();
                            history.Setup();
                            string pack = Directory.GetFiles(Path.Combine(history.DirectoryPath, "objects", "pack"), "*.pack").Single();
                            if (PackLayout.Inspect(pack, GitObjectFormat.Sha1).Fixed != history.Commits.Count)
                                throw new InvalidDataException("Generated history no longer has fixed-Huffman commits.");
                        }
                        if (group.Key == "history") Check(history.DirectoryPath, history.Tip, history.Previous);
                        else
                        {
                            using var copy = new ReaderFixture(false, false, empty: true);
                            string pack = GitLayouts.Prepare(history, group.Key, copy.DirectoryPath,
                                Environment.GetEnvironmentVariable("LOKAD_GIT_BENCH_PACKS"));
                            if (!packNames.Add(pack)) throw new InvalidDataException("Identical Git pack layouts.");
                            Check(copy.DirectoryPath, history.Tip, history.Previous);
                        }
                        break;
                    case "baseline" when group.Key is "loose" or "packed":
                        var reader = new ReaderBenchmarks { Packed = group.Key == "packed" };
                        try
                        {
                            reader.Setup();
                            Check(reader.DirectoryPath, reader.Tip, reader.Tagged);
                        }
                        finally { reader.Cleanup(); }
                        break;
                    default:
                        var blob = new BlobStreamBenchmarks { Layout = Enum.Parse<BlobLayout>(group.Key) };
                        try
                        {
                            blob.Setup();
                            Check(blob.DirectoryPath, blob.Id, blob.Id);
                        }
                        finally { blob.Cleanup(); }
                        break;
                }
            }
        }
        finally { history?.Cleanup(); }
    }

    private static void PrepareRefs(ReaderFixture fixture, string layout)
    {
        int count = layout == "refs10" ? 10 : 10_000;
        bool nested = layout is NestedPresent or LongPresent;
        bool deep = layout == LongPresent;
        string root = fixture.DirectoryPath;
        using (var writer = File.CreateText(Path.Combine(root, "packed-refs")))
        {
            writer.NewLine = "\n";
            writer.WriteLine("# pack-refs with: peeled fully-peeled sorted ");
            if (nested) writer.WriteLine($"{fixture.TipId} refs/heads/feature/work");
            writer.WriteLine($"{fixture.TipId} refs/heads/main");
            writer.WriteLine($"{fixture.FirstCommitId} refs/heads/topic");
            int remotes = count - (nested ? 6 : 4) - (deep ? 1 : 0);
            for (int i = 0; i < remotes; i++)
                writer.WriteLine($"{fixture.TipId} refs/remotes/origin/feature{i:D6}");
            writer.WriteLine($"{fixture.FirstCommitId} refs/tags/light");
            if (nested) writer.WriteLine($"{fixture.FirstCommitId} refs/tags/release/2026/v1");
            if (deep) writer.WriteLine($"{fixture.FirstCommitId} refs/tags/{DeepTag}");
            writer.WriteLine($"{fixture.TagId} refs/tags/v1");
            writer.WriteLine($"^{fixture.TaggedCommitId}");
        }
        File.WriteAllText(Path.Combine(root, "refs/heads/topic"), fixture.TaggedCommitId + "\n");
        if (nested)
        {
            Directory.CreateDirectory(Path.Combine(root, "refs/heads/feature"));
            Directory.CreateDirectory(Path.Combine(root, "refs/remotes/origin"));
            Directory.CreateDirectory(Path.Combine(root, "refs/tags/release/2026"));
        }
        if (deep) Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(root, "refs/tags", DeepTag))!);

        var repo = Repository.Open(root);
        if (repo.EnumerateReferences().Count() != count || repo.FindReference("absent") != null ||
            repo.FindReference("v1")?.Id != ObjectId.Parse(fixture.TagId) ||
            repo.ResolveCommit("topic").ToString() != fixture.TaggedCommitId ||
            repo.ResolveCommit("refs/tags/v1").ToString() != fixture.TaggedCommitId ||
            repo.ResolveCommit("main").ToString() != fixture.TipId ||
            nested && (repo.FindReference("release/2026/v1")?.Id != ObjectId.Parse(fixture.FirstCommitId) ||
                       repo.FindReference("origin/feature000123")?.Id != ObjectId.Parse(fixture.TipId)) ||
            deep && repo.FindReference("refs/tags/" + DeepTag)?.Id != ObjectId.Parse(fixture.FirstCommitId))
            throw new InvalidDataException($"Unexpected reference fixture in {layout}.");
    }

    internal static void VerifyReferences()
    {
        foreach (var layout in Cases().Where(c => c.Suite == "refs").Select(c => c.Fixture).Distinct())
        {
            using var fixture = new ReaderFixture(false, true);
            PrepareRefs(fixture, layout);
            var names = File.ReadLines(Path.Combine(fixture.DirectoryPath, "packed-refs"))
                .Where(line => line[0] is not ('#' or '^'))
                .Select(line => line[(line.IndexOf(' ') + 1)..]).ToArray();
            if (!names.SequenceEqual(names.Order(StringComparer.Ordinal)))
                throw new InvalidDataException($"Unsorted packed references in {layout}.");
        }
    }
}
