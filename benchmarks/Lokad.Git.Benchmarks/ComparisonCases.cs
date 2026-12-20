using System.IO.Enumeration;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal static partial class LibGit2Comparison
{
    private const string PrunedRefs = "refs10000-pruned";
    private const string NoHeads = "refs10000-no-heads";
    private const string NoTags = "refs10000-no-tags";
    private const string Restored = "refs10000-restored";
    private const string NestedPresent = "refs10000-nested-present";
    private const string NestedMissing = "refs10000-nested-missing";
    private const string DepthPresent = "refs10000-depth-present";
    private const string DepthMissing = "refs10000-depth-missing";
    private const string LongPresent = "refs10000-long-present";
    private const string LongMissing = "refs10000-long-missing";
    private const string Partial2 = "refs10000-long-partial2";
    private const string Partial63 = "refs10000-long-partial63";
    private const string Rotating = "refs10000-rotate3";
    private const string Cycling = Rotating + "-cycle";
    private const string Clustered = Rotating + "-cluster";
    private const string Mixed = Rotating + "-mixed";
    private static readonly string[] RotationLayouts = [Rotating, Cycling, Clustered, Mixed];
    private static readonly string[] ReferenceLayouts =
        ["refs10", "refs10000", PrunedRefs, NoHeads, NoTags, Restored, NestedPresent, NestedMissing,
            DepthPresent, DepthMissing, LongPresent, LongMissing, Partial2, Partial63];
    private static readonly (string Kind, string Prefix, string Name)[] NestedNames =
    [
        ("branch", "refs/heads/", "feature/work"),
        ("tag", "refs/tags/", "release/2026/v1"),
        ("remote", "refs/remotes/", "origin/feature000123")
    ];

    // Keep the suffix length fixed within each layout. Each depth has a distinct first directory.
    private static readonly (int Depth, string Name)[] DepthTags = MakeTags(66, 2, 8, 9, 16, 32);
    private static readonly (int Depth, string Name)[] LongTags = MakeTags(242, 32, 48, 64);

    private static (int Depth, string Name)[] MakeTags(int length, params int[] depths) =>
        depths.Select(depth => (Depth: depth, Name: new string('s', length - 1 - 2 * depth) + "/" +
                string.Concat(Enumerable.Repeat("x/", depth - 1)) + "v1"))
            .OrderBy(t => t.Name, StringComparer.Ordinal).ToArray();

    private static (int Depth, string Name)[] TagsFor(string layout) => layout switch
    {
        DepthPresent or DepthMissing => DepthTags,
        LongPresent or LongMissing or Partial2 or Partial63 => LongTags,
        _ => []
    };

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

        foreach (var layout in RotationLayouts)
        {
            yield return new("refs", layout, layout, Query.Open, true);
            yield return new("refs", layout, layout + "-full-tag", Query.Reference, true, "refs/tags/v1");
        }
        foreach (var layout in ReferenceLayouts)
        {
            if (TagsFor(layout) is { Length: > 0 } tags)
            {
                foreach (var (depth, name) in tags)
                {
                    if (depth == 64)
                    {
                        yield return new("refs", layout, $"{layout}-{depth}-full-tag", Query.Reference, true, "refs/tags/" + name);
                        yield return new("refs", layout, $"{layout}-{depth}-tag", Query.Reference, true, name);
                    }
                    if (layout is Partial2 or Partial63) continue;
                    yield return new("refs", layout, $"{layout}-{depth}-full-tag", Query.Reference, Argument: "refs/tags/" + name);
                    yield return new("refs", layout, $"{layout}-{depth}-tag", Query.Reference, Argument: name);
                }
                continue;
            }
            if (layout is NestedPresent or NestedMissing)
            {
                foreach (var (kind, prefix, name) in NestedNames)
                {
                    yield return new("refs", layout, $"{layout}-full-{kind}", Query.Reference, Argument: prefix + name);
                    yield return new("refs", layout, $"{layout}-{kind}", Query.Reference, Argument: name);
                }
                continue;
            }
            bool pruned = layout is PrunedRefs or NoHeads or NoTags or Restored;
            if (!pruned) yield return new("refs", layout, layout, Query.Open, true);
            foreach (var (suffix, name) in new[] { ("branch", "main"), ("tag", "v1"),
                ("full-branch", "refs/heads/main"), ("full-tag", "refs/tags/v1"), ("override", "topic") })
            {
                if (pruned && suffix == "override") continue;
                if (!pruned && (layout == "refs10000" || suffix == "full-tag"))
                    yield return new("refs", layout, $"{layout}-{suffix}", Query.Reference, true, name);
                yield return new("refs", layout, $"{layout}-{suffix}", Query.Reference, Argument: name);
                if (!pruned) yield return new("refs", layout, $"{layout}-{suffix}", Query.Resolve, Argument: name);
            }
            if (pruned) continue;
            if (layout == "refs10000")
            {
                yield return new("refs", layout, $"{layout}-miss", Query.Reference, true, "absent");
                yield return new("refs", layout, layout, Query.EndpointPair, true);
            }
            yield return new("refs", layout, $"{layout}-miss", Query.Reference, Argument: "absent");
            yield return new("refs", layout, layout, Query.Commit);
            yield return new("refs", layout, layout, Query.Endpoints);
            yield return new("refs", layout, layout, Query.EndpointPair);
        }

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
        yield return new("trees", tree, tree + "-middle", Query.Find, true, "file05000.txt");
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
                    case "refs" when RotationLayouts.Contains(group.Key):
                        using (var first = new ReaderFixture(false, true))
                        using (var second = new ReaderFixture(false, true))
                        using (var third = new ReaderFixture(false, true))
                        {
                            PrepareRefs(first, group.Key, 0);
                            PrepareRefs(second, group.Key, 1);
                            PrepareRefs(third, group.Key, 2);
                            string[] cycle = [first.DirectoryPath, second.DirectoryPath, third.DirectoryPath];
                            foreach (var item in group)
                                Compare(item, first.DirectoryPath, ObjectId.Parse(first.TipId),
                                    ObjectId.Parse(first.TaggedCommitId), smoke, options, cycle: cycle);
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

    private static void PrepareRefs(ReaderFixture fixture, string layout, int rotation = -1)
    {
        int count = layout == "refs10" ? 10 : 10_000;
        var tags = TagsFor(layout);
        bool nested = tags.Length > 0 || layout is NestedPresent or NestedMissing;
        bool present = layout is NestedPresent or DepthPresent or LongPresent;
        int partial = layout switch { Partial2 => 2, Partial63 => 63, _ => 0 };
        bool varying = layout is Cycling or Clustered or Mixed;
        string RemoteId(int index)
        {
            if (!varying) return index == rotation ? fixture.FirstCommitId : fixture.TipId;
            int group = layout == Clustered ? index / 4 : index;
            return ((group + rotation) % 3) switch
            {
                0 => fixture.FirstCommitId,
                1 => fixture.TaggedCommitId,
                _ => fixture.TipId
            };
        }

        string RemoteName(int index) => layout == Mixed
            ? $"refs/remotes/team{index / 500:D2}/{index:D6}/{new string('x', index % 12 + 2)}"
            : $"refs/remotes/origin/feature{index:D6}";

        using (var writer = File.CreateText(Path.Combine(fixture.DirectoryPath, "packed-refs")))
        {
            writer.NewLine = "\n";
            writer.WriteLine("# pack-refs with: peeled fully-peeled sorted ");
            if (nested) writer.WriteLine($"{fixture.TipId} refs/heads/feature/work");
            writer.WriteLine($"{fixture.TipId} refs/heads/main");
            writer.WriteLine($"{fixture.FirstCommitId} refs/heads/topic");
            int remotes = count - (nested ? 6 : 4) - tags.Length;
            for (int i = 0; i < remotes; i++)
                writer.WriteLine($"{RemoteId(i)} {RemoteName(i)}");
            writer.WriteLine($"{fixture.FirstCommitId} refs/tags/light");
            if (nested) writer.WriteLine($"{fixture.FirstCommitId} refs/tags/release/2026/v1");
            foreach (var (_, name) in tags)
                writer.WriteLine($"{fixture.FirstCommitId} refs/tags/{name}");
            writer.WriteLine($"{fixture.TagId} refs/tags/v1");
            writer.WriteLine($"^{fixture.TaggedCommitId}");
        }
        bool hasOverride = layout is not (PrunedRefs or NoHeads or Restored);
        if (layout is PrunedRefs or NoHeads)
            Directory.Delete(Path.Combine(fixture.DirectoryPath, "refs/heads"));
        if (hasOverride)
            File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs/heads/topic"), fixture.TaggedCommitId + "\n");
        if (layout is PrunedRefs or NoTags)
            Directory.Delete(Path.Combine(fixture.DirectoryPath, "refs/tags"));
        if (present)
        {
            foreach (var (_, prefix, name) in NestedNames)
                Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(fixture.DirectoryPath, prefix + name))!);
        }
        foreach (var (depth, name) in tags)
        {
            int levels = present ? depth : depth == 64 ? partial : 0;
            if (levels == 0) continue;
            string path = Path.Combine(fixture.DirectoryPath, "refs/tags", string.Join('/', name.Split('/').Take(levels)));
            Directory.CreateDirectory(path);
        }
        var repo = Repository.Open(fixture.DirectoryPath);
        if (repo.EnumerateReferences().Count() != count || repo.FindReference("absent") != null ||
            repo.FindReference("v1")?.Id != ObjectId.Parse(fixture.TagId) ||
            repo.ResolveCommit("topic").ToString() != (hasOverride ? fixture.TaggedCommitId : fixture.FirstCommitId) ||
            repo.ResolveCommit("refs/tags/v1").ToString() != fixture.TaggedCommitId ||
            repo.ResolveCommit("main").ToString() != fixture.TipId)
            throw new InvalidDataException("Unexpected reference fixture.");
        if (rotation >= 0)
        {
            int index = 0;
            foreach (var reference in repo.EnumerateReferences())
            {
                if (!reference.Name.StartsWith("refs/remotes/", StringComparison.Ordinal)) continue;
                if (reference.Name != RemoteName(index) || reference.Id != ObjectId.Parse(RemoteId(index)))
                    throw new InvalidDataException($"Unexpected remote at {index} in {layout}.");
                index++;
            }
            if (index != count - 4) throw new InvalidDataException($"Unexpected remote count in {layout}.");
        }
        if (nested)
            foreach (var (kind, prefix, name) in NestedNames)
            {
                string path = Path.Combine(fixture.DirectoryPath, prefix + name);
                var expected = ObjectId.Parse(kind == "tag" ? fixture.FirstCommitId : fixture.TipId);
                if (Directory.Exists(Path.GetDirectoryName(path)) != present ||
                    repo.FindReference(name)?.Id != expected || repo.FindReference(prefix + name)?.Id != expected)
                    throw new InvalidDataException($"Unexpected nested reference {name} in {layout}.");
            }
        int length = tags == LongTags ? 242 : 66;
        foreach (var (depth, name) in tags)
        {
            var expected = new GitReference("refs/tags/" + name, ObjectId.Parse(fixture.FirstCommitId));
            string path = Path.Combine(fixture.DirectoryPath, "refs/tags");
            int existing = 0;
            foreach (string part in name.Split('/').Take(depth))
            {
                path = Path.Combine(path, part);
                if (!Directory.Exists(path)) break;
                existing++;
            }
            if (name.Length != length || name.Count(c => c == '/') != depth ||
                existing != (present ? depth : depth == 64 ? partial : 0) ||
                repo.FindReference(name) != expected || repo.FindReference(expected.Name) != expected)
                throw new InvalidDataException($"Unexpected tag at depth {depth} in {layout}.");
        }
    }

    internal static void VerifyReferences()
    {
        foreach (var layout in ReferenceLayouts.Concat(RotationLayouts))
        {
            using var fixture = new ReaderFixture(false, true);
            PrepareRefs(fixture, layout, RotationLayouts.Contains(layout) ? 0 : -1);
            var names = File.ReadLines(Path.Combine(fixture.DirectoryPath, "packed-refs"))
                .Where(line => line[0] is not ('#' or '^'))
                .Select(line => line[(line.IndexOf(' ') + 1)..]).ToArray();
            if (!names.SequenceEqual(names.Order(StringComparer.Ordinal)))
                throw new InvalidDataException($"Unsorted packed references in {layout}.");
        }
    }
}
