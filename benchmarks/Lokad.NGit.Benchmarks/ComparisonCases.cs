using System.IO.Enumeration;
using Lokad.NGit.Fixtures;

namespace Lokad.NGit.Benchmarks;

internal static partial class LibGit2Comparison
{
    private sealed record Case(string Suite, string Fixture, string Name, Query Query,
        bool Fresh = false, string Argument = "", int Capacity = 32768)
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

        foreach (var layout in new[] { "refs10", "refs10000" })
        {
            foreach (var (suffix, name) in new[] { ("branch", "main"), ("tag", "v1"),
                ("full-branch", "refs/heads/main"), ("full-tag", "refs/tags/v1"), ("override", "topic") })
            {
                yield return new("refs", layout, $"{layout}-{suffix}", Query.Reference, Argument: name);
                yield return new("refs", layout, $"{layout}-{suffix}", Query.Resolve, Argument: name);
            }
            yield return new("refs", layout, $"{layout}-miss", Query.Reference, Argument: "absent");
            yield return new("refs", layout, layout, Query.Commit);
            yield return new("refs", layout, layout, Query.Endpoints);
            yield return new("refs", layout, layout, Query.EndpointPair);
        }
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
                case "--smoke" or "--list" or "--reverse": break;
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

    private static void RunCases(Case[] cases, bool smoke)
    {
        HistoryBenchmarks? history = null;
        var packNames = new HashSet<string>();
        try
        {
            foreach (var group in cases.GroupBy(c => c.Fixture))
            {
                void Check(string directory, ObjectId tip, ObjectId previous)
                {
                    foreach (var item in group) Compare(item, directory, tip, previous, smoke);
                }

                switch (group.First().Suite)
                {
                    case "refs":
                        using (var fixture = new ReaderFixture(false, true))
                        {
                            PrepareRefs(fixture, int.Parse(group.Key.AsSpan(4)));
                            Check(fixture.DirectoryPath, ObjectId.Parse(fixture.TipId), ObjectId.Parse(fixture.TaggedCommitId));
                        }
                        break;
                    case "repack":
                    case "baseline" when group.Key == "history":
                        if (history is null)
                        {
                            history = new HistoryBenchmarks();
                            history.Setup();
                            string pack = Directory.GetFiles(Path.Combine(history.DirectoryPath, "objects", "pack"), "*.pack").Single();
                            if (GitLayouts.Inspect(pack).Fixed != history.Commits.Count)
                                throw new InvalidDataException("Generated history no longer has fixed-Huffman commits.");
                        }
                        if (group.Key == "history") Check(history.DirectoryPath, history.Tip, history.Previous);
                        else
                        {
                            using var copy = new ReaderFixture(false, false, empty: true);
                            string pack = GitLayouts.Prepare(history, group.Key, copy.DirectoryPath,
                                Environment.GetEnvironmentVariable("NGIT_BENCH_PACKS"));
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

    private static void PrepareRefs(ReaderFixture fixture, int count)
    {
        using (var writer = File.CreateText(Path.Combine(fixture.DirectoryPath, "packed-refs")))
        {
            writer.NewLine = "\n";
            writer.WriteLine("# pack-refs with: peeled fully-peeled sorted ");
            writer.WriteLine($"{fixture.TipId} refs/heads/main");
            writer.WriteLine($"{fixture.FirstCommitId} refs/heads/topic");
            for (int i = 0; i < count - 4; i++)
                writer.WriteLine($"{fixture.TipId} refs/remotes/origin/feature{i:D6}");
            writer.WriteLine($"{fixture.FirstCommitId} refs/tags/light");
            writer.WriteLine($"{fixture.TagId} refs/tags/v1");
            writer.WriteLine($"^{fixture.TaggedCommitId}");
        }
        File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs/heads/topic"), fixture.TaggedCommitId + "\n");
        var repo = Repository.Open(fixture.DirectoryPath);
        if (repo.EnumerateReferences().Count() != count || repo.FindReference("absent") != null ||
            repo.FindReference("v1")?.Id != ObjectId.Parse(fixture.TagId) ||
            repo.ResolveCommit("topic").ToString() != fixture.TaggedCommitId ||
            repo.ResolveCommit("refs/tags/v1").ToString() != fixture.TaggedCommitId ||
            repo.ResolveCommit("main").ToString() != fixture.TipId)
            throw new InvalidDataException("Unexpected reference fixture.");
    }

    internal static void VerifyReferences()
    {
        using var fixture = new ReaderFixture(false, true);
        PrepareRefs(fixture, 10);
    }
}
