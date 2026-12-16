using BenchmarkDotNet.Running;
using Lokad.NGit.Benchmarks;

new BlobHashBenchmarks().Verify();
if (args is ["--smoke"])
{
    Console.WriteLine("Verified SHA-1 and SHA-256 blob IDs.");
    return 0;
}

var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args).ToArray();
if (summaries.Length == 0)
    return args.Any(arg => arg is "--list" or "--help" or "--info" or "--version") ? 0 : 1;

return summaries.All(summary => !summary.HasCriticalValidationErrors &&
    summary.Reports.Length > 0 && summary.Reports.All(report => report.Success)) ? 0 : 1;
