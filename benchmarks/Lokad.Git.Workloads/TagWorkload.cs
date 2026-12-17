using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal sealed partial class Workloads
{
    internal ObjectId CompetingTags(int count, bool skew, bool annotated)
    {
        var tree = Tree([]);
        var stem = Commit(tree, 100);
        var entries = new SortedDictionary<string, ObjectId>(StringComparer.Ordinal);
        for (int i = 0; i < count - 2; i++)
        {
            stem = Commit(tree, 101 + i, stem);
            entries[$"stem/{i:D5}"] = stem;
        }

        // The short branch is discovered first. Normally the longer branch
        // wins on distance. When both predate their fork, ten candidates
        // are already visible before the walk reaches the longer branch.
        int date = skew ? 80 : 100 + count;
        entries["long"] = Commit(tree, date + 1, Commit(tree, date, stem));
        entries["short"] = Commit(tree, date + 2, stem);
        var tip = Commit(tree, 103 + count, entries["short"], entries["long"]);
        if (annotated)
        {
            // Both the lightweight tag and the older annotation sort
            // before the winner. Each branch still counts as one candidate.
            foreach (string branch in new[] { "long", "short" })
            {
                string older = branch + "-a", newer = branch + "-b";
                entries[older] = Annotation(entries[branch], older, "commit");
                entries[newer] = Annotation(entries[branch], newer, "commit", 1700000200);
            }
        }
        Publish(tip);
        WriteTags(entries);
        return tip;
    }

    internal ObjectId[] Tags(int commits, int count)
    {
        var ids = Graph(commits, merges: true);
        _rows.Clear();
        var isolated = Commit(Tree([]), commits + 1);
        var inner = Annotation(ids[^1], "inner", "commit");
        var latest = Annotation(inner, "latest", "tag");
        var entries = new SortedDictionary<string, ObjectId>(StringComparer.Ordinal)
        {
            ["latest"] = latest,
            ["same"] = ids[^1],
            ["unreachable"] = isolated
        };
        for (int i = 0; i < count; i++)
        {
            string name = $"release/{i:D5}";
            var id = ids[i * (ids.Length - 1) / count];
            entries[name] = i % 2 == 0 ? Annotation(id, name, "commit") : id;
        }
        PackFixture.Write(Packs, sha256, _rows);
        WriteTags(entries);
        return ids;
    }

    private ObjectId Annotation(ObjectId target, string name, string kind, int date = 1700000100) =>
        Add("tag", Encoding.UTF8.GetBytes($"object {target}\ntype {kind}\ntag {name}\n" +
            $"tagger Build <build@example.org> {date} +0000\n\nRelease\n"));

    private void WriteTags(SortedDictionary<string, ObjectId> entries)
    {
        using var writer = File.CreateText(Path.Combine(DirectoryPath, "packed-refs"));
        writer.NewLine = "\n";
        writer.WriteLine("# pack-refs with: sorted ");
        foreach (var (name, id) in entries) writer.WriteLine($"{id} refs/tags/{name}");
    }
}
