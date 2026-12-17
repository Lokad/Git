using System.Text;

namespace Lokad.Git;

public sealed partial class Repository
{
    // Discover the nearest selected tip for each commit using a breadth-first
    // walk. A merge can have paths of unequal length to a common ancestor.
    private IReadOnlySet<ObjectId> FetchBoundaries(GitFetchOptions options, IEnumerable<ObjectId> roots,
        IReadOnlySet<ObjectId> previous, CancellationToken token)
    {
        var remote = _refs.ReadShallow(token);
        if (options.Unshallow)
        {
            if (remote.Count != 0) throw new GitFetchRejectedException("A shallow source cannot provide full ancestry.");
            return remote;
        }
        if (options.Depth == null && options.Deepen == null)
            return remote.Count == 0 ? previous : remote.Concat(previous).ToHashSet();

        var limit = options.Depth ?? options.Deepen!.Value + 1;
        HashSet<ObjectId> result = [];
        HashSet<ObjectId> seen = [];
        Queue<(ObjectId Id, int Depth)> pending = new();
        using var cursor = new PackStore.Cursor(_packs);
        foreach (var id in options.Deepen.HasValue ? previous : roots)
        {
            token.ThrowIfCancellationRequested();
            var target = PeelWithInfo(id, null, token, cursor);
            if (target.Kind == GitObjectKind.Commit && seen.Add(target.Id)) pending.Enqueue((target.Id, 1));
        }
        while (pending.TryDequeue(out var item))
        {
            token.ThrowIfCancellationRequested();
            if (item.Depth == limit || remote.Contains(item.Id))
            {
                result.Add(item.Id);
                continue;
            }
            foreach (var parent in ReadCommit(item.Id, token, cursor).Parents)
                if (seen.Add(parent)) pending.Enqueue((parent, item.Depth + 1));
        }
        result.UnionWith(remote);
        return result;
    }

    private static void StageBoundaries(ReferenceFiles transaction, string path, IReadOnlySet<ObjectId> boundaries,
        CancellationToken token)
    {
        transaction.Stage(path, boundaries.Count == 0 ? null : output =>
        {
            foreach (var id in boundaries)
            {
                token.ThrowIfCancellationRequested();
                output.Write(Encoding.ASCII.GetBytes(id + "\n"));
                if (output.Position > 32 << 20) throw new NotSupportedException("Shallow metadata exceeds 32 MiB.");
            }
        }, token);
    }
}
