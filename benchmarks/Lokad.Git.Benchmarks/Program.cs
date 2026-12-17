using BenchmarkDotNet.Running;
using Lokad.Git.Benchmarks;

if (args is ["--prepare-packs", var destination])
{
    GitLayouts.Export(destination);
    return 0;
}

if (args is ["--compare-libgit2", ..])
    return LibGit2Comparison.Run(args[1..]);

new BlobHashBenchmarks().Verify();
if (args is ["--smoke"])
{
    LibGit2Comparison.VerifyReferences();
    foreach (bool sha256 in new[] { false, true })
    {
        using (var delta = new Lokad.Git.Fixtures.ReaderFixture(sha256, false, empty: true))
            new BlobCase("mixed", 4096, Depth: 8, Mixed: true).Prepare(delta, sha256);
        using (var graph = new Lokad.Git.Fixtures.ReaderFixture(sha256, false, empty: true))
            new Workloads(graph, sha256).Graph(100, merges: true);
        using (var tree = new Lokad.Git.Fixtures.ReaderFixture(sha256, false, empty: true))
            new Workloads(tree, sha256).DirectoryTree(200, 80);
        using (var replaced = new Lokad.Git.Fixtures.ReaderFixture(sha256, false, empty: true))
            new Workloads(replaced, sha256).Replacement(40);
        using (var objects = new Lokad.Git.Fixtures.ReaderFixture(sha256, false, empty: true))
            new Workloads(objects, sha256).Storage(8, 64);
    }
    foreach (bool sha256 in new[] { false, true })
    foreach (bool packed in new[] { false, true })
    {
        var reader = new ReaderBenchmarks { Sha256 = sha256, Packed = packed };
        try { reader.Setup(); }
        finally { reader.Cleanup(); }
    }
    foreach (var layout in Enum.GetValues<BlobLayout>())
    {
        var stream = new BlobStreamBenchmarks { Layout = layout };
        try { stream.Setup(); }
        finally { stream.Cleanup(); }
    }
    var history = new HistoryBenchmarks();
    try { history.Setup(); }
    finally { history.Cleanup(); }
    Console.WriteLine("Verified SHA-1 and SHA-256 blob IDs, loose and packed readers, blob streams and generated history.");
    return 0;
}

var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args).ToArray();
if (summaries.Length == 0)
    return args.Any(arg => arg is "--list" or "--help" or "--info" or "--version") ? 0 : 1;

return summaries.All(summary => !summary.HasCriticalValidationErrors &&
    summary.Reports.Length > 0 && summary.Reports.All(report => report.Success)) ? 0 : 1;
