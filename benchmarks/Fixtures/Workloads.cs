using System.Security.Cryptography;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// Generate objects and expected results together. The fixture owns the directory
// so a failed preflight also cleans up all packs.
internal sealed partial class Workloads(ReaderFixture fixture, bool sha256 = false, int seed = 1729)
{
    private readonly List<(string Id, string Type, byte[] Data)> _rows = [];
    private readonly Random _random = new(seed);
    internal string DirectoryPath => fixture.DirectoryPath;
    private string Packs => Path.Combine(DirectoryPath, "objects", "pack");

    private ObjectId Add(string type, byte[] data)
    {
        byte[] raw = [.. Encoding.ASCII.GetBytes(FormattableString.Invariant($"{type} {data.Length}\0")), .. data];
        var id = new ObjectId(sha256 ? SHA256.HashData(raw) : SHA1.HashData(raw));
        _rows.Add((id.ToString(), type, data));
        return id;
    }

    private ObjectId Tree(IEnumerable<(string Entry, ObjectId Id)> items)
    {
        using var buffer = new MemoryStream();
        foreach (var (entry, id) in items)
        {
            buffer.Write(Encoding.UTF8.GetBytes(entry));
            buffer.WriteByte(0);
            buffer.Write(Convert.FromHexString(id.ToString()));
        }
        return Add("tree", buffer.ToArray());
    }

    private ObjectId Commit(ObjectId tree, int index, params ObjectId[] parents)
    {
        var links = string.Concat(parents.Select(p => $"parent {p}\n"));
        int author = _random.Next(32);
        var identity = FormattableString.Invariant($"Contributor {author} <dev{author}@example.org> {1700000000 + index * 30} +0000\n");
        var message = FormattableString.Invariant($"Update module {index % 17} (#{index})\n");
        if (index % 12 == 0) message += "\n" + new string('x', _random.Next(200, 2000)) + "\n";
        return Add("commit", Encoding.UTF8.GetBytes($"tree {tree}\n{links}author {identity}committer {identity}\n{message}"));
    }

    private void Publish(ObjectId tip, IReadOnlyList<(string Id, string Type, byte[] Data)>? rows = null)
    {
        PackFixture.Write(Packs, sha256, rows ?? _rows);
        File.WriteAllText(Path.Combine(DirectoryPath, "refs", "heads", "main"), tip + "\n");
    }

    internal static readonly int[] RangeDepths = [1000, 10000, 20000, 25000, 100000];

    internal ObjectId[] Graph(int count, bool merges)
    {
        var ids = ExtendGraph([], count, merges);
        var repo = Repository.Open(DirectoryPath);
        var expected = ids.Reverse();
        int take = count > 100 ? 100 : 10;
        if (!repo.WalkHistory(ids[^1]).Select(c => c.Id).SequenceEqual(expected) ||
            !repo.WalkHistory(ids[^1], GitHistoryOrder.Topological).Select(c => c.Id).SequenceEqual(expected) ||
            !repo.WalkRange(ids[^(take + 1)], ids[^1]).Select(c => c.Id).SequenceEqual(expected.Take(take)) ||
            !repo.MergeBases(ids[^2], ids[^3]).SequenceEqual([ids[merges ? ^4 : ^3]]))
            throw new InvalidDataException("Unexpected history order, range or merge base.");
        return ids;
    }

    internal ObjectId[] ExtendGraph(ObjectId[] previous, int count, bool merges)
    {
        var ids = BuildGraph(previous, count, merges);
        Publish(ids[^1]);
        return ids;
    }

    internal static readonly string[] RangeLayouts = ["newest", "clustered", "interleaved", "shuffled", "fork", "split"];

    internal ObjectId[] RangeByLayout(int count, string layout)
    {
        // Keep the IDs identical across the four permutations. For the
        // long fork, compare the same two branches in one and two packs.
        if (count < 204 || count % 2 != 0) throw new ArgumentOutOfRangeException(nameof(count));
        bool fork = layout is "fork" or "split";
        var ids = BuildGraph([], count, merges: !fork, fork: fork);
        var rows = _rows.ToArray();
        switch (layout)
        {
            case "newest":
                Array.Reverse(rows);
                break;
            case "clustered":
                rows = _rows.OrderBy(r => r.Type, StringComparer.Ordinal).ToArray();
                break;
            case "interleaved":
                // Put even and odd commits in opposite halves of the pack.
                for (int i = 0; i < count; i++)
                    _rows.CopyTo(i * 3, rows, (i / 2 + i % 2 * (count / 2)) * 3, 3);
                break;
            case "shuffled":
                _random.Shuffle(rows);
                break;
            case "fork":
                break;
            case "split":
                int split = count / 2 * 3;
                PackFixture.Write(Packs, sha256, rows[..split]);
                rows = rows[split..];
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(layout));
        }
        Publish(ids[^1], rows);
        var repo = Repository.Open(DirectoryPath);
        if (!repo.WalkHistory(ids[^1]).Select(c => c.Id).SequenceEqual(ids.Reverse()) ||
            !repo.WalkRange(ids[^101], ids[^1]).Select(c => c.Id).SequenceEqual(ids.TakeLast(100).Reverse()))
            throw new InvalidDataException("Changing the pack layout changed the history.");
        return ids;
    }

    private ObjectId[] BuildGraph(ObjectId[] previous, int count, bool merges, bool fork = false)
    {
        // Every tenth commit merges two branches forked three commits earlier.
        // Unique increasing dates give a known order for both traversals.
        _rows.Clear();
        var ids = new ObjectId[count];
        previous.CopyTo(ids, 0);
        for (int i = previous.Length; i < count; i++)
        {
            var blob = Add("blob", Encoding.UTF8.GetBytes(FormattableString.Invariant($"version = {i}\n")));
            var tree = Tree([("100644 version", blob)]);
            ids[i] = i == 0 ? Commit(tree, i) :
                fork && i == count / 2 ? Commit(tree, i, ids[0]) :
                fork && i == count - 101 ? Commit(tree, i, ids[i - 1], ids[count / 2 - 1]) :
                merges && i % 10 == 9 ? Commit(tree, i, ids[i - 1], ids[i - 2]) :
                Commit(tree, i, ids[i - (merges && i % 10 == 8 ? 2 : 1)]);
        }
        return ids;
    }

    internal (ObjectId Tip, ObjectId Previous, GitPath[] Paths) DirectoryTree(int width, int distinct)
    {
        var entries = Enumerable.Range(0, width).Select(i =>
            (Entry: FormattableString.Invariant($"100644 file{i:D5}.txt"),
             Id: Add("blob", Encoding.UTF8.GetBytes(FormattableString.Invariant($"line {i}\n"))))).ToArray();
        var previous = Commit(Tree(entries), 0);
        // Scattered content and executable-bit changes.
        for (int i = 0; i < width; i += 100)
            entries[i] = i % 200 == 0 ? (entries[i].Entry, entries[i + 1].Id) :
                ("100755" + entries[i].Entry[6..], entries[i].Id);
        var tip = Commit(Tree(entries), 1, previous);
        Publish(tip);
        var order = Enumerable.Range(0, width).ToArray();
        _random.Shuffle(order);
        var paths = order.Take(distinct).Select(i => new GitPath(entries[i].Entry[7..])).ToArray();
        var repo = Repository.Open(DirectoryPath);
        if (!repo.EnumerateFiles(tip).Select(e => e.Id).SequenceEqual(entries.Select(e => e.Id)) ||
            !repo.Compare(previous, tip).Select(e => e.Path.ToString()).SequenceEqual(
                entries.Where((_, i) => i % 100 == 0).Select(e => e.Entry[7..])) ||
            repo.Compare(tip, tip).Any() || repo.FindEntry(tip, new GitPath("file09999.zz")) != null)
            throw new InvalidDataException("Unexpected tree contents or diff.");
        for (int i = 0; i < paths.Length; i++)
            if (repo.FindEntry(tip, paths[i])?.Id != entries[order[i]].Id)
                throw new InvalidDataException("Unexpected rotating lookup result.");
        return (tip, previous, paths);
    }

    internal (ObjectId Tip, ObjectId Previous) Replacement(int count)
    {
        List<(string, ObjectId)> before = [], after = [];
        List<GitChange> expected = [];
        for (int i = 0; i < count; i++)
        {
            string key = FormattableString.Invariant($"file{i:D5}");
            int kind = i % 4;
            string oldName = kind == 3 ? key + "-a" : key;
            string newName = kind == 3 ? key + "-b" : key;
            var oldId = Add("blob", Encoding.UTF8.GetBytes("before/" + key));
            var newId = kind == 1 ? oldId : Add("blob", Encoding.UTF8.GetBytes("after/" + key));
            GitFileMode mode = kind switch
            {
                1 => GitFileMode.Executable, 2 => GitFileMode.SymbolicLink, _ => GitFileMode.Regular
            };
            before.Add(("100644 " + oldName, oldId));
            after.Add((Convert.ToString((int)mode, 8) + " " + newName, newId));
            var a = new GitTreeEntry(new GitPath(oldName), GitFileMode.Regular, oldId);
            var b = new GitTreeEntry(new GitPath(newName), mode, newId);
            if (kind == 3)
            {
                expected.Add(new(GitChangeKind.Deleted, a, null));
                expected.Add(new(GitChangeKind.Added, null, b));
            }
            else
                expected.Add(new(kind switch
                {
                    1 => GitChangeKind.ModeChanged, 2 => GitChangeKind.TypeChanged, _ => GitChangeKind.Modified
                }, a, b));
        }
        var previous = Commit(Tree(before), 0);
        var tip = Commit(Tree(after), 1, previous);
        Publish(tip);
        if (!Repository.Open(DirectoryPath).Compare(previous, tip).SequenceEqual(expected))
            throw new InvalidDataException("Incorrect full replacement diff.");
        return (tip, previous);
    }

    internal ObjectId[] Storage(int packCount, int count = 512) =>
        StorageSeries(packCount, count).Select(r => r.Id).ToArray();

    internal (ObjectId Id, byte[] Payload)[] StorageSeries(int packCount, int count)
    {
        // Identical objects across layouts. Each of the 64 requests selects
        // a different group of eight entries, shuffled before any timing.
        var rows = Enumerable.Range(0, count).Select(_ =>
        {
            var data = new byte[2048];
            _random.NextBytes(data);
            return PackFixture.Blob(data, sha256);
        }).ToArray();
        foreach (var chunk in rows.Chunk(count / packCount))
            PackFixture.Write(Packs, sha256, chunk);
        var indices = Enumerable.Range(0, count / 8).Select(i => i * 8).ToArray();
        _random.Shuffle(indices);
        var repo = Repository.Open(DirectoryPath);
        foreach (int i in indices)
        {
            using var obj = repo.ReadObject(ObjectId.Parse(rows[i].Id));
            using var buffer = new MemoryStream();
            obj.Content.CopyTo(buffer);
            if (!buffer.ToArray().AsSpan().SequenceEqual(rows[i].Data))
                throw new InvalidDataException("Unexpected object bytes.");
        }
        return indices.Select(i => (ObjectId.Parse(rows[i].Id), rows[i].Data)).ToArray();
    }
}
