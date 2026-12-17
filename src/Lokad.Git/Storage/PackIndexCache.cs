namespace Lokad.Git;

// Admit new indexes to the scan queue. Promote an index only on reuse of
// an exact ID, never on a directory scan. Otherwise a working set slightly
// above capacity can evict every index just before the next pass needs it.
internal sealed class PackIndexCache(long capacity)
{
    private readonly Dictionary<string, LinkedListNode<(string Path, PackIndex Index)>> _entries = new();
    private readonly LinkedList<(string Path, PackIndex Index)> _reused = new();
    private readonly LinkedList<(string Path, PackIndex Index)> _scanned = new();
    private readonly Lock _gate = new();
    private long _used, _protected;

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
            var node = Match(_reused) ?? Match(_scanned);
            if (node == null) return null;
            if (node == _reused.First) return node.Value.Path;
            if (node.List == _scanned) _protected += node.Value.Index.Size;
            node.List!.Remove(node);
            _reused.AddFirst(node);
            // Leave room for new packs to become frequent. Demotion does
            // not evict an index while the whole working set fits.
            while (_protected > capacity - capacity / 16)
            {
                var old = _reused.Last!;
                _protected -= old.Value.Index.Size;
                _reused.RemoveLast();
                _scanned.AddFirst(old);
            }
            return node.Value.Path;
        }

        LinkedListNode<(string Path, PackIndex Index)>? Match(LinkedList<(string Path, PackIndex Index)> entries)
        {
            for (var node = entries.First; node != null; node = node.Next)
            {
                token.ThrowIfCancellationRequested();
                if (node.Value.Index.FindOffset(id) >= 0) return node;
            }
            return null;
        }
    }

    internal void Remember(string path, PackIndex index)
    {
        lock (_gate)
        {
            Remove(path);
            if (index.Size > capacity) return;
            while (_used + index.Size > capacity) Remove((_scanned.Last ?? _reused.Last!).Value.Path);
            _entries.Add(path, _scanned.AddFirst((path, index)));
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
        if (node.List == _reused) _protected -= node.Value.Index.Size;
        node.List!.Remove(node);
        _used -= node.Value.Index.Size;
    }
}
