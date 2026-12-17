using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// Explicit local-only input. Never emit path names, identities or file data.
// The manifest with object and pack IDs also belongs in ignored local output.
internal sealed class LocalSnapshot
{
    internal HashSet<ObjectId> Reachable { get; }
    internal HashSet<ObjectId> Range { get; } = [];
    internal (ObjectId Id, byte[] Bytes)[] Blobs { get; }
    internal ObjectId[] History { get; }
    internal GitTreeEntry[] Files { get; }

    internal LocalSnapshot(string directory)
    {
        byte[] Read(params string[] args) => GitCli.RunAsync(directory, args).GetAwaiter().GetResult();
        string Text(params string[] args) => Encoding.UTF8.GetString(Read(args)).TrimEnd();
        if (Text("rev-parse", "--is-shallow-repository") != "false")
            throw new InvalidDataException("A complete local snapshot is required.");
        string tip = Text("rev-parse", "--verify", "HEAD^{commit}");
        var repo = Repository.Open(directory);
        var history = Text("rev-list", "--parents", tip).Split('\n');
        Reachable = history.Select(line => ObjectId.Parse(line[..tip.Length])).ToHashSet();
        History = Text("rev-list", "--first-parent", tip).Split('\n').Select(ObjectId.Parse).ToArray();
        if (History.Length > 100)
        {
            Range = Text("rev-list", $"{History[100]}..{tip}").Split('\n').Select(ObjectId.Parse).ToHashSet();
            Console.WriteLine($"# range first_parent_steps=100 commits={Range.Count}");
        }
        int merges = history.Count(line => line.Count(c => c == ' ') > 1);
        int refs = Text("for-each-ref", "--format=X").Count(c => c == 'X');
        var tree = Read("ls-tree", "-r", "-l", "-z", tip);
        var blobs = new Dictionary<ObjectId, int>();
        var entries = new List<GitTreeEntry>();
        foreach (var range in tree.AsSpan().Split((byte)0))
        {
            var entry = tree.AsSpan()[range];
            if (entry.IsEmpty) continue;
            int tab = entry.IndexOf((byte)'\t');
            var fields = Encoding.ASCII.GetString(entry[..tab]).Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var id = ObjectId.Parse(fields[2]);
            entries.Add(new GitTreeEntry(new GitPath(entry[(tab + 1)..]),
                (GitFileMode)Convert.ToInt32(fields[0], 8), id));
            if (fields[1] == "blob" && int.TryParse(fields[3], out int size) && size <= 8 * 1024 * 1024)
                blobs.TryAdd(id, size);
        }
        Files = entries.ToArray();
        Blobs = blobs.OrderByDescending(row => row.Value).Take(4)
            .Select(row => (row.Key, Read("cat-file", "blob", row.Key.ToString()))).ToArray();
        Console.WriteLine($"# sampled_blobs={Blobs.Length} sampled_bytes={Blobs.Sum(b => b.Bytes.Length)}");
        Console.WriteLine($"# snapshot tip={tip} commits={history.Length} merges={merges} refs={refs} files={Files.Length}");
        string packs = Path.Combine(repo.CommonDirectory, "objects", "pack");
        if (Directory.Exists(packs))
        {
            foreach (var index in Directory.EnumerateFiles(packs, "pack-*.idx").Order(StringComparer.Ordinal))
            {
                var lines = Text("verify-pack", "-v", index).Split('\n');
                var depths = lines.Where(row => row.Length > tip.Length && row[tip.Length] == ' ' &&
                    ObjectId.TryParse(row.AsSpan(0, tip.Length), out _)).Select(row =>
                    {
                        var columns = row.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                        return columns.Length == 7 ? int.Parse(columns[5]) : 0;
                    }).ToArray();
                var hash = ObjectId.Parse(Path.GetFileNameWithoutExtension(index)[5..]);
                Console.WriteLine($"# pack={hash} entries={depths.Length} deltas={depths.Count(d => d > 0)} " +
                    $"max_depth={depths.DefaultIfEmpty().Max()}");
            }
        }
        var objects = Text("cat-file", "--batch-all-objects", "--batch-check=%(objecttype) %(objectsize)");
        foreach (var group in objects.Split('\n').Select(row => row.Split(' ')).GroupBy(row => row[0]))
        {
            var sizes = group.Select(row => long.Parse(row[1])).Order().ToArray();
            Console.WriteLine($"# {group.Key} count={sizes.Length} median_B={sizes[sizes.Length / 2]} " +
                $"p95_B={sizes[(int)(sizes.Length * 0.95)]} max_B={sizes[^1]}");
        }
    }
}
