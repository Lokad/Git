namespace Lokad.Git.Benchmarks;

internal sealed class PathAccess(int capacity, int seed)
{
    internal IEnumerable<(string Name, int[][] Passes)> Orders()
    {
        int roots = capacity + 1;
        int[] scan = Enumerable.Range(0, roots).ToArray();
        yield return ("single", [new int[roots]]);
        yield return ("sequential", [scan]);

        var random = new Random(seed);
        var shuffled = new int[16][];
        for (int i = 0; i < shuffled.Length; i++)
        {
            shuffled[i] = scan.ToArray();
            random.Shuffle(shuffled[i]);
        }
        yield return ("shuffled", shuffled);

        int hot = Math.Min(16, roots);
        yield return ("mixed", [scan.SelectMany(i => new[] { i, i % hot }).ToArray()]);

        // A policy that resists scans also needs to adapt to a new working set.
        int[] first = Enumerable.Range(0, capacity).ToArray();
        int[] second = Enumerable.Range(capacity, capacity).ToArray();
        yield return ("switch", [first, first, second, second]);
    }

    // Replay the same requests without touching the reader. These are counts
    // for a model of the path cache alone, excluding the three warmup passes.
    internal void Report(string label, int[][] passes, int samples)
    {
        long Count(bool randomVictim = false, bool selective = false)
        {
            var random = new Random(seed);
            var present = new bool[2 * capacity];
            var slots = new int[capacity];
            int used = 0, oldest = 0;
            long misses = 0;
            for (int pass = 0; pass < 3 + samples; pass++)
            foreach (int id in passes[pass % passes.Length])
            {
                if (present[id]) continue;
                if (pass >= 3) misses++;
                int slot;
                if (used < slots.Length) slot = used++;
                else
                {
                    if (selective && random.Next(16) != 0) continue;
                    slot = randomVictim ? random.Next(slots.Length) : oldest;
                    oldest = (oldest + 1) % slots.Length;
                    present[slots[slot]] = false;
                }
                slots[slot] = id;
                present[id] = true;
            }
            return misses;
        }

        Console.WriteLine($"# {label} modeled_misses requests={(long)samples * passes[0].Length} " +
            $"fifo={Count()} random={Count(randomVictim: true)} selective={Count(selective: true)}");
    }
}
