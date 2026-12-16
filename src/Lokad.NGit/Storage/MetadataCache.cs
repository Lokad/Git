namespace Lokad.NGit;

// FIFO cache of immutable values, keyed only by verified IDs. Callers account
// for the retained payload and decoded data. Never hold the lock over I/O.
internal sealed class MetadataCache<T>(int budget) where T : class
{
    private readonly Dictionary<ObjectId, T> _entries = [];
    private readonly Queue<(ObjectId Id, int Cost)> _insertionOrder = [];
    private readonly Lock _gate = new();
    private readonly int _maxEntryCost = budget / 4;
    private int _remaining = budget;

    internal T? Find(ObjectId id)
    {
        lock (_gate)
            return _entries.GetValueOrDefault(id);
    }

    internal void Remember(ObjectId id, T value, int cost)
    {
        // Bound the entry count even for empty trees, and keep a single large
        // object from evicting the entire working set.
        cost = Math.Max(cost, 512);
        if (cost > _maxEntryCost) return;

        lock (_gate)
        {
            if (_entries.ContainsKey(id)) return;
            while (_remaining < cost)
            {
                var oldest = _insertionOrder.Dequeue();
                _entries.Remove(oldest.Id);
                _remaining += oldest.Cost;
            }
            _entries.Add(id, value);
            _insertionOrder.Enqueue((id, cost));
            _remaining -= cost;
        }
    }
}
