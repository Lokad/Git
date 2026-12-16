using System.Text;
using Lokad.NGit.Fixtures;

namespace Lokad.NGit.Benchmarks;

internal sealed partial class Workloads
{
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
        using var writer = File.CreateText(Path.Combine(DirectoryPath, "packed-refs"));
        writer.NewLine = "\n";
        writer.WriteLine("# pack-refs with: sorted ");
        foreach (var (name, id) in entries) writer.WriteLine($"{id} refs/tags/{name}");
        return ids;

        ObjectId Annotation(ObjectId target, string name, string kind)
        {
            return Add("tag", Encoding.UTF8.GetBytes($"object {target}\ntype {kind}\ntag {name}\n" +
                "tagger Build <build@example.org> 1700000100 +0000\n\nRelease\n"));
        }
    }
}
