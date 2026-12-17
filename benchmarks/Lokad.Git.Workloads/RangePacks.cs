using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal static class RangePacks
{
    internal static readonly string[] Layouts = ["level1", "default"];

    internal static void Export(string destination)
    {
        foreach (bool sha256 in new[] { false, true })
        foreach (string layout in Layouts)
        {
            using var fixture = new ReaderFixture(sha256, false, empty: true);
            Prepare(new Workloads(fixture, sha256), sha256, layout, false, null);
            string output = Directory.CreateDirectory(Folder(destination, sha256, layout)).FullName;
            Copy(Path.Combine(fixture.DirectoryPath, "objects", "pack"), output);
        }
    }

    private static string Folder(string directory, bool sha256, string layout) =>
        Path.Combine(directory, sha256 ? "sha256" : "sha1", layout);

    private static void Copy(string source, string destination)
    {
        string pack = Directory.GetFiles(source, "pack-*.pack").Single();
        foreach (var path in new[] { pack, Path.ChangeExtension(pack, ".idx") })
            File.Copy(path, Path.Combine(destination, Path.GetFileName(path)));
    }

    internal static ObjectId[] Prepare(Workloads input, bool sha256, string layout, bool smoke, string? source)
    {
        var ids = input.Graph(smoke ? 100 : 10000, merges: true);
        string root = input.DirectoryPath;
        string directory = Path.Combine(root, "objects", "pack");
        var original = Directory.GetFiles(directory, "pack-*.idx").Single();
        var names = PackLayout.IndexNames(original, ids[0].Format);
        void Git(params string[] args) => GitCli.RunAsync(root, args).GetAwaiter().GetResult();
        if (layout == "standard")
        {
            Git("-c", "pack.threads=1", "repack", "-adfF");
        }
        else if (source == null)
        {
            // Keep deltas out of both packs to isolate compression on the same IDs.
            Git("-c", "pack.threads=1", "-c", "pack.compression=" + (layout == "level1" ? "1" : "-1"),
                "repack", "-adfF", "--window=0");
        }
        else
        {
            File.Delete(original);
            File.Delete(Path.ChangeExtension(original, ".pack"));
            Copy(Folder(source, sha256, layout), directory);
        }
        string file = Directory.GetFiles(directory, "*.pack").Single();
        if (!PackLayout.IndexNames(Path.ChangeExtension(file, ".idx"), ids[0].Format).SequenceEqual(names))
            throw new InvalidDataException("Range pack does not match the generated history.");
        Git("fsck", "--strict");
        var blocks = PackLayout.Inspect(file, ids[0].Format);
        if (layout == "standard")
        {
            Console.WriteLine($"# range-repeat commits_fixed={blocks.Fixed} commits_dynamic={blocks.Dynamic} " +
                $"deltas={blocks.Deltas} {Path.GetFileName(file)}");
            return ids;
        }
        if (blocks.Fixed + blocks.Dynamic != ids.Length || blocks.Deltas != 0)
            throw new InvalidDataException("Expected one fixed or dynamic block per commit and no deltas.");
        Console.WriteLine($"# range-repack-{layout} commits_fixed={blocks.Fixed} commits_dynamic={blocks.Dynamic} {Path.GetFileName(file)}");
        return ids;
    }
}
