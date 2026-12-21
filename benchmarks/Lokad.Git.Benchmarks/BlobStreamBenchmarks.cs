using BenchmarkDotNet.Attributes;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

public enum BlobLayout
{
    Loose4MiB,
    Loose8MiB,
    Packed4KiB,
    Delta32x4KiB
}

[MemoryDiagnoser]
public class BlobStreamBenchmarks
{
    [ParamsAllValues]
    public BlobLayout Layout { get; set; }

    private ReaderFixture _fixture = null!;
    private Repository _repository = null!;
    private ObjectId _id;
    internal string DirectoryPath => _fixture.DirectoryPath;
    internal ObjectId Id => _id;

    [GlobalSetup]
    public void Setup()
    {
        _fixture = new ReaderFixture(sha256: false, packed: false, empty: true);
        var (id, expected) = Layout switch
        {
            BlobLayout.Loose4MiB => Loose(4),
            BlobLayout.Loose8MiB => Loose(8),
            BlobLayout.Packed4KiB => Packed(0),
            BlobLayout.Delta32x4KiB => Packed(32),
            _ => throw new InvalidOperationException()
        };
        _repository = Repository.Open(_fixture.DirectoryPath);
        _id = ObjectId.Parse(id);
        using var actual = new MemoryStream(expected.Length);
        Verify(CopyVerified);
        Verify(Copy);
        Verify(Copy);

        void Verify(Action<Stream> read)
        {
            actual.SetLength(0);
            read(actual);
            if (!actual.GetBuffer().AsSpan(0, (int)actual.Length).SequenceEqual(expected))
                throw new InvalidOperationException("The streamed blob differs from the generated input.");
        }
    }

    private (string Id, byte[] Data) Loose(int sizeMiB)
    {
        var data = new byte[sizeMiB * 1024 * 1024];
        for (int i = 0; i < data.Length; i++)
            data[i] = (byte)((i * 31) ^ (i >> 8));
        return (_fixture.WriteLoose("blob", data), data);
    }

    private (string Id, byte[] Data) Packed(int depth)
    {
        var rows = Enumerable.Range(0, depth + 1).Select(i =>
        {
            var content = new byte[4096];
            content[^1] = (byte)i;
            return PackFixture.Blob(content);
        }).ToArray();

        var packs = Path.Combine(_fixture.DirectoryPath, "objects", "pack");
        PackFixture.Write(packs, false, rows, (file, i) =>
        {
            if (i == 0)
                PackFixture.WriteEntry(file, 3, rows[0].Data);
            else
                // REF_DELTA from a 4096-byte base. Copy 4095 bytes, then replace the last byte.
                PackFixture.WriteEntry(file, 7, [0x80, 0x20, 0x80, 0x20, 0xb0, 0xff, 0x0f, 1, (byte)i],
                    Convert.FromHexString(rows[i - 1].Id));
        });
        return (rows[^1].Id, rows[^1].Data);
    }

    [GlobalCleanup]
    public void Cleanup() => _fixture?.Dispose();

    [Benchmark]
    public void ReadBlob() => Copy(Stream.Null);

    // Exercise the raw object API, including its checks for changed packed bytes.
    [Benchmark]
    public void VerifyAndCopyBlob() => CopyVerified(Stream.Null);

    private void CopyVerified(Stream destination)
    {
        using var blob = _repository.ReadObject(_id);
        blob.Content.CopyTo(destination);
    }

    private void Copy(Stream destination)
    {
        using var blob = _repository.OpenBlob(_id);
        blob.CopyTo(destination);
    }
}
