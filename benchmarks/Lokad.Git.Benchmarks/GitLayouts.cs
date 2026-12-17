using System.Buffers.Binary;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// Repack independent copies so selecting or reversing cases cannot change the input.
internal static class GitLayouts
{
    internal static readonly string[] Layouts = ["git-level1", "git-no-delta", "git-default"];

    internal static void Export(string destination)
    {
        var history = new HistoryBenchmarks();
        try
        {
            history.Setup();
            foreach (var layout in Layouts)
            {
                using var copy = new ReaderFixture(false, false, empty: true);
                var name = Prepare(history, layout, copy.DirectoryPath, null);
                var output = Directory.CreateDirectory(Path.Combine(destination, layout));
                foreach (string ext in new[] { ".pack", ".idx" })
                {
                    var file = Path.ChangeExtension(name, ext);
                    File.Copy(Path.Combine(copy.DirectoryPath, "objects", "pack", file), Path.Combine(output.FullName, file));
                }
            }
        }
        finally { history.Cleanup(); }
    }

    internal static string Prepare(HistoryBenchmarks history, string layout, string directory, string? source)
    {
        var origin = source == null ? Path.Combine(history.DirectoryPath, "objects", "pack") : Path.Combine(source, layout);
        var input = Directory.GetFiles(origin, "pack-*.pack").Single();
        foreach (var file in new[] { input, Path.ChangeExtension(input, ".idx") })
            File.Copy(file, Path.Combine(directory, "objects", "pack", Path.GetFileName(file)));
        File.WriteAllText(Path.Combine(directory, "refs", "heads", "main"), history.Tip + "\n");
        if (source == null)
        {
            var args = new List<string> { "-c", "pack.threads=1" };
            if (layout == "git-level1") args.AddRange(["-c", "pack.compression=1"]);
            args.AddRange(["repack", "-adfF"]);
            if (layout != "git-default") args.Add("--window=0");
            GitCli.RunAsync(directory, args.ToArray()).GetAwaiter().GetResult();
        }
        GitCli.RunAsync(directory, "fsck", "--strict").GetAwaiter().GetResult();

        string pack = Directory.GetFiles(Path.Combine(directory, "objects", "pack"), "*.pack").Single();
        var original = Directory.GetFiles(Path.Combine(history.DirectoryPath, "objects", "pack"), "*.idx").Single();
        var names = IndexNames(original);
        if (!IndexNames(Path.ChangeExtension(pack, ".idx")).SequenceEqual(names))
            throw new InvalidDataException("Git changed the benchmark object set.");
        var blocks = Inspect(pack);
        Console.WriteLine($"# {layout} {blocks.Fixed} fixed, {blocks.Dynamic} dynamic commits, {blocks.Deltas} deltas, {Path.GetFileName(pack)}");
        if (layout == "git-level1" && blocks.Fixed != history.Commits.Count)
            Console.WriteLine("# WARNING Git level 1 did not produce exclusively fixed blocks. Compare pack hashes between runs.");
        if ((layout == "git-level1" ? blocks.Fixed + blocks.Dynamic : blocks.Dynamic) != history.Commits.Count ||
            (layout == "git-default" ? blocks.Deltas == 0 : blocks.Deltas != 0))
            throw new InvalidDataException("Unexpected Git pack encoding. Check Git and zlib versions.");
        var repo = Repository.Open(directory);
        if (!repo.WalkFirstParent(history.Tip, int.MaxValue).Select(c => c.Id).SequenceEqual(history.Commits.Reverse()))
            throw new InvalidDataException("Git changed the benchmark walk.");
        return Path.GetFileName(pack);
    }

    private const int Names = 8 + 4 * 256;

    private static ReadOnlySpan<byte> IndexNames(string path)
    {
        var index = File.ReadAllBytes(path);
        int count = BinaryPrimitives.ReadInt32BigEndian(index.AsSpan(Names - 4));
        return index.AsSpan(Names, checked(count * 20));
    }

    // The generated v2 fixture is small enough to use only 32-bit pack offsets.
    internal static (int Fixed, int Dynamic, int Deltas) Inspect(string path)
    {
        var pack = File.ReadAllBytes(path);
        var index = File.ReadAllBytes(Path.ChangeExtension(path, ".idx"));
        int count = BinaryPrimitives.ReadInt32BigEndian(index.AsSpan(Names - 4));
        int fixedCount = 0, dynamicCount = 0, deltas = 0;
        for (int i = 0; i < count; ++i)
        {
            int p = BinaryPrimitives.ReadInt32BigEndian(index.AsSpan(Names + count * 24 + i * 4));
            int type = (pack[p] >> 4) & 7;
            if (type is 6 or 7) deltas++;
            if (type != 1) continue;
            while ((pack[p++] & 128) != 0) { }
            // Skip the zlib header. BFINAL plus BTYPE determines a single block.
            switch (pack[p + 2] & 7)
            {
                case 3: fixedCount++; break;
                case 5: dynamicCount++; break;
            }
        }
        return (fixedCount, dynamicCount, deltas);
    }
}
