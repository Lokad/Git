using System.Security.Cryptography;
using BenchmarkDotNet.Attributes;

namespace Lokad.NGit.Benchmarks;

[MemoryDiagnoser]
public class BlobHashBenchmarks
{
    // BCL baselines. Include the object header in the hash and keep setup out of the timings.
    private readonly byte[] _blob = [.. "blob 4096\0"u8, .. new byte[4096]];

    [Benchmark]
    public byte[] Sha1() => SHA1.HashData(_blob);

    [Benchmark]
    public byte[] Sha256() => SHA256.HashData(_blob);

    public void Verify()
    {
        // git hash-object --stdin over 4096 zero bytes in each repository format.
        if (Convert.ToHexStringLower(Sha1()) != "08e7df176454f3ee5eeda13efa0adaa54828dfd8" ||
            Convert.ToHexStringLower(Sha256()) != "cf44a8c0198d2340d521afd733c10608b61af33c9c46e1ea19192f05d7e01127")
        {
            throw new InvalidOperationException("The benchmark input produced an unexpected Git blob ID.");
        }
    }
}
