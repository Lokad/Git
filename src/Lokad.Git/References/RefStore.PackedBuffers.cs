namespace Lokad.Git;

internal sealed partial class RefStore
{
    private sealed partial class PackedTable
    {
        // A newly scanned table is eligible for reuse until the first
        // lookup or byte comparison. Publication and reuse are mutually
        // exclusive. A published buffer stays immutable for all readers.
        internal sealed class Validated(string path, GitObjectFormat format, byte[] bytes, int start, int count)
        {
            internal readonly string Path = path;
            internal readonly GitObjectFormat Format = format;
            internal readonly int Start = start;
            internal readonly int Count = count;
            private byte[]? _bytes = bytes;
            private bool _published = bytes.Length < LargeTableBytes;
            internal volatile bool Retain;

            internal byte[]? Publish(bool reading)
            {
                lock (this)
                {
                    if (_published) return _bytes;
                    _published = true;
                    if (reading)
                    {
                        int reads = Volatile.Read(ref _skipRecycling);
                        if (reads < MaxSkippedOpens)
                            Interlocked.CompareExchange(ref _skipRecycling, reads + 1, reads);
                    }
                    if (_bytes != null) Remember(this);
                    return _bytes;
                }
            }

            // Comparing layouts must not make an unclaimed buffer immutable.
            internal byte[]? PublishedBytes()
            {
                lock (this) return _published ? _bytes : null;
            }

            internal byte[]? TakeUnused(int length)
            {
                lock (this)
                {
                    if (_published || _bytes?.Length != length) return null;
                    var buffer = _bytes;
                    _bytes = null;
                    return buffer;
                }
            }
        }

        // Keep two candidates for buffer reuse until publication. A race
        // or collection can cost another validating scan.
        private static readonly WeakReference<Validated> Recent = new(null!);
        private static readonly WeakReference<Validated> Other = new(null!);

        // Published buffers are immutable. More readers can share them
        // without delaying reuse of unclaimed buffers on unrelated opens.
        private static readonly WeakReference<Validated>[] Published =
            Enumerable.Range(0, 16).Select(_ => new WeakReference<Validated>(null!)).ToArray();

        // A hit returns the table and its slot. On a miss prefer a collected
        // slot, then evict by path hash so a rotation cannot flush the cache.
        // Another thread may replace a slot at any time. A reader uses only
        // the strong reference it obtained while checking the path and format.
        private static Validated? FindPublished(string path, GitObjectFormat format, out int slot)
        {
            int home = path.GetHashCode() & (Published.Length - 1);
            slot = -1;
            for (int i = 0; i < Published.Length; i++)
            {
                int index = (home + i) & (Published.Length - 1);
                if (!Published[index].TryGetTarget(out var existing))
                {
                    if (slot < 0) slot = index;
                }
                else if (existing.Path == path && existing.Format == format)
                {
                    slot = index;
                    return existing;
                }
            }
            if (slot < 0) slot = home;
            return null;
        }

        private static void Remember(Validated table)
        {
            FindPublished(table.Path, table.Format, out int slot);
            Published[slot].SetTarget(table);
        }

        private static Validated? FindValidated(string path, GitObjectFormat format)
        {
            if (Recent.TryGetTarget(out var table) && table.Path == path && table.Format == format)
                return table;
            if (Other.TryGetTarget(out table) && table.Path == path && table.Format == format)
                return table;
            return FindPublished(path, format, out _);
        }

        private static Validated? ValidateTable(string path, GitObjectFormat format, byte[] bytes)
        {
            int start = SortedStart(bytes);
            return bytes.Length > 4096 && start != 0 && ValidateSorted(bytes, start, format, out int count)
                ? new Validated(path, format, bytes, start, count) : null;
        }

        // For each first read of a large table, skip one recycling attempt
        // so batches of opens followed by reads need only one scan per table.
        // This bounded estimate can miss racing changes. Only the lock on
        // the validated table decides buffer ownership.
        private static int _skipRecycling;
        private const int MaxSkippedOpens = 64;
        private const int LargeTableBytes = 85_000;

        // A path hash is only a hint for choosing a buffer. A collision
        // cannot select a table for lookup or bypass byte comparison.
        [ThreadStatic] private static int _lastDonorHash;
        [ThreadStatic] private static bool _reopenedDonor;

        private static bool AlternatingPair(string path, bool known)
        {
            // If two successive opens want the buffers we just reclaimed,
            // give both paths a slot again instead of retaining a stale one.
            bool reopened = !known && _lastDonorHash != 0 && _lastDonorHash == path.GetHashCode();
            bool pair = reopened && _reopenedDonor;
            _reopenedDonor = reopened && !pair;
            if (known || pair) _lastDonorHash = 0;
            return pair;
        }

        private static byte[]? TakeUnused(int length)
        {
            if (length < LargeTableBytes) return null;
            int reads = Volatile.Read(ref _skipRecycling);
            if (reads > 0)
            {
                Interlocked.CompareExchange(ref _skipRecycling, reads - 1, reads);
                return null;
            }
            if (!Other.TryGetTarget(out var older)) return null;

            // Always recycling the oldest buffer evicts every table before
            // its next use in a rotation. After a successful donation, keep
            // one candidate for comparison and recycle the newer one.
            if ((older.Retain || _lastDonorHash != 0) && Recent.TryGetTarget(out var newer) &&
                newer.TakeUnused(length) is { } buffer)
            {
                older.Retain = true;
                Recent.SetTarget(older);
                _lastDonorHash = newer.Path.GetHashCode();
                return buffer;
            }
            var reused = older.TakeUnused(length);
            _lastDonorHash = reused == null ? 0 : older.Path.GetHashCode();
            return reused;
        }

        internal bool HasReplacements(string path, GitObjectFormat format)
        {
            var previous = FindValidated(path, format);
            bool pair = AlternatingPair(path, previous != null);
            var published = previous?.Publish(reading: false);
            // ReadSnapshot returns the original array only after comparing
            // every byte on one newly opened handle.
            var bytes = MetadataFile.ReadSnapshot(path, MaxTableBytes, published, default,
                reuse: published == null && !pair ? TakeUnused : null);
            if (bytes == null) return false;
            var table = ReferenceEquals(bytes, published) ? previous : ValidateTable(path, format, bytes);
            if (table == null)
                return Parse(bytes, format, default).Keys.Any(name => name.StartsWith("refs/replace/", StringComparison.Ordinal));

            // File stamps and lookup results belong to a single reader.
            // Delay their allocation until the first read of a large table.
            if (bytes.Length < LargeTableBytes)
                _last = new Snapshot(table, bytes);
            else
                _unread = table;
            if (table != previous)
            {
                if (Recent.TryGetTarget(out var recent) && recent.Path != path)
                    Other.SetTarget(recent);
                Recent.SetTarget(table);
            }
            return false;
        }
    }
}
