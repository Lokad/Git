namespace Lokad.Git;

// Keep recently used packs when adding a new index crosses the byte budget.
// A directory scan for a missing ID must not promote every index it inspects.
internal sealed class PackIndexCache(long capacity)
{
    private readonly Dictionary<string, LinkedListNode<(string Path, PackIndex Index)>> _entries = new();
    private readonly LinkedList<(string Path, PackIndex Index)> _recent = new();
    private readonly Lock _gate = new();
    private long _used;

    internal PackIndex? Find(string path)
    {
        lock (_gate)
            return _entries.TryGetValue(path, out var node) ? node.Value.Index : null;
    }

    // Only suggest a path. The caller must reopen both files before extraction.
    internal string? Candidate(ObjectId id, CancellationToken token)
    {
        lock (_gate)
        {
            for (var node = _recent.First; node != null; node = node.Next)
            {
                token.ThrowIfCancellationRequested();
                if (node.Value.Index.FindOffset(id) < 0) continue;
                if (node != _recent.First)
                {
                    _recent.Remove(node);
                    _recent.AddFirst(node);
                }
                return node.Value.Path;
            }
        }
        return null;
    }

    internal void Remember(string path, PackIndex index)
    {
        lock (_gate)
        {
            Remove(path);
            if (index.Size > capacity) return;
            while (_used + index.Size > capacity) Remove(_recent.Last!.Value.Path);
            _entries.Add(path, _recent.AddFirst((path, index)));
            _used += index.Size;
        }
    }

    internal void Forget(string path)
    {
        lock (_gate) Remove(path);
    }

    private void Remove(string path)
    {
        if (!_entries.Remove(path, out var node)) return;
        _recent.Remove(node);
        _used -= node.Value.Index.Size;
    }
}
