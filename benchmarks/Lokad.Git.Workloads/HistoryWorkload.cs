using System.Text;

namespace Lokad.Git.Benchmarks;

internal sealed partial class Workloads
{
    internal sealed record HistoryFixture(ObjectId[] Stem, ObjectId A, ObjectId B,
        ObjectId Left, ObjectId Right, ObjectId Isolated);

    internal HistoryFixture CrossingHistory(int depth)
    {
        var tree = Tree([]);
        var stem = new ObjectId[depth];
        stem[0] = Commit(tree, 100);
        for (int i = 1; i < stem.Length; i++) stem[i] = Commit(tree, i + 100, stem[i - 1]);
        // Both children predate their parents. Time order can therefore
        // exhaust the entire stem before visiting the other side.
        var a = Commit(tree, 90, stem[^1]);
        var b = Commit(tree, 80, stem[^1]);
        var left = Commit(tree, depth + 102, a, b);
        var right = Commit(tree, depth + 101, b, a);
        var isolated = Commit(tree, 1);
        Publish(left);
        return new(stem, a, b, left, right, isolated);
    }

    internal (ObjectId[] Tips, GitTreeEntry First, GitTreeEntry Last) SharedSubtree(int width, int count)
    {
        var file = Add("blob", "shared\n"u8.ToArray());
        var directory = Tree(Enumerable.Range(0, width).Select(i => ($"100644 item-{i:D6}", file)));
        var tips = new ObjectId[count];
        for (int i = 0; i < count; i++)
        {
            var marker = Add("blob", Encoding.ASCII.GetBytes($"change {i}\n"));
            var root = Tree([("40000 shared", directory), ("100644 version", marker)]);
            tips[i] = i == 0 ? Commit(root, i) : Commit(root, i, tips[i - 1]);
        }
        Publish(tips[^1]);
        GitTreeEntry Entry(int i) => new(new($"shared/item-{i:D6}"), GitFileMode.Regular, file);
        return (tips, Entry(0), Entry(width - 1));
    }
}
