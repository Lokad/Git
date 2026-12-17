using System.Text;

namespace Lokad.Git.Benchmarks;

internal sealed partial class Workloads
{
    internal sealed record MoveSet(ObjectId Before, ObjectId After, GitTreeEntry[] Sources, GitTreeEntry[] Targets)
    {
        internal bool Matches(GitRenameDetection mode, GitChange[] result)
        {
            int moves = mode switch
            {
                GitRenameDetection.Exact => Sources.Length / 2,
                GitRenameDetection.Similarity => 3 * Sources.Length / 4,
                _ => 0
            };
            // "after/" sorts before "before/". A paired deletion drops out.
            if (result.Length != 2 * Sources.Length - moves) return false;
            for (int i = 0; i < Sources.Length; i++)
            {
                var change = result[i];
                if (change.After != Targets[i]) return false;
                if (i < moves)
                {
                    if (change.Kind != GitChangeKind.Renamed || change.Before != Sources[i] ||
                        change.Similarity != (i < Sources.Length / 2 ? 100 : 75)) return false;
                }
                else
                {
                    if (change.Kind != GitChangeKind.Added || change.Before != null || change.Similarity != null)
                        return false;
                    var removed = result[Sources.Length + i - moves];
                    if (removed.Kind != GitChangeKind.Deleted || removed.Before != Sources[i] ||
                        removed.After != null || removed.Similarity != null) return false;
                }
            }
            return true;
        }
    }

    internal MoveSet Moves(int count)
    {
        var before = new GitTreeEntry[count];
        var after = new GitTreeEntry[count];
        for (int i = 0; i < count; i++)
        {
            string key = FormattableString.Invariant($"{i:D5}");
            string text = $"{key} a\n{key} b\n{key} c\n{key} d\n";
            var id = Add("blob", Encoding.ASCII.GetBytes(text));
            before[i] = new GitTreeEntry(new GitPath($"before/{key}"), GitFileMode.Regular, id);
            if (i >= count / 2)
            {
                var target = i < 3 * count / 4 ? text.Replace('d', 'x') : text.Replace(' ', '-');
                id = Add("blob", Encoding.ASCII.GetBytes(target));
            }
            after[i] = new GitTreeEntry(new GitPath($"after/{key}"), GitFileMode.Executable, id);
        }
        var a = Commit(Directory("before", "100644", before), 0);
        var b = Commit(Directory("after", "100755", after), 1, a);
        Publish(b);
        return new MoveSet(a, b, before, after);

        ObjectId Directory(string name, string mode, GitTreeEntry[] entries)
        {
            var tree = Tree(entries.Select(e => ($"{mode} {e.Path.ToString()[(name.Length + 1)..]}", e.Id)));
            return Tree([($"40000 {name}", tree)]);
        }
    }
}
