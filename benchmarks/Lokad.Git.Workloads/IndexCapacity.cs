using System.Buffers.Binary;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

// 60,000 entries at exactly 20 bytes per packed object always select the
// dense 16-byte reverse map. Account for both that map and the entire index.
internal sealed class IndexCapacity(ReaderFixture fixture, bool sha256, bool smoke)
{
    private readonly Dictionary<string, (ObjectId Id, long Value)> _probes = [];
    private readonly string _packs = Path.Combine(fixture.DirectoryPath, "objects", "pack");
    private (ObjectId Id, long Value)[] _order = [];
    private readonly int _entries = smoke ? 128 : 60_000;
    private readonly Repository _reader = Repository.Open(fixture.DirectoryPath);

    internal void Populate(bool overflow)
    {
        int count = smoke ? (overflow ? 4 : 2) : sha256 ? (overflow ? 82 : 76) : (overflow ? 104 : 96);
        long bytes = 0;
        while (_probes.Count < count)
        {
            long first = (long)_probes.Count * _entries;
            var rows = new (string Id, string Type, byte[] Data)[_entries];
            for (int i = 0; i < rows.Length; i++)
            {
                var data = new byte[8];
                BinaryPrimitives.WriteInt64BigEndian(data, first + i);
                rows[i] = PackFixture.Blob(data, sha256);
            }
            var file = PackFixture.Write(_packs, sha256, rows, (s, i) => Write(s, rows[i].Data));
            if (new FileInfo(file).Length != 12 + rows.Length * 20 + (sha256 ? 32 : 20))
                throw new InvalidDataException("Unexpected fixed-size pack.");
            _probes.Add(Path.ChangeExtension(file, ".idx"), (ObjectId.Parse(rows[^1].Id), first + rows.Length - 1));
        }
        // Repeatedly visiting exactly the same directory order stresses
        // eviction when the last index displaces the start of the next pass.
        var paths = Directory.GetFiles(_packs, "pack-*.idx");
        _order = paths.Select(path => _probes[path]).ToArray();
        foreach (var path in paths) bytes += new FileInfo(path).Length + 16L * _entries;
        if (_order.Length != count || !smoke && (bytes > 256L << 20) != overflow)
            throw new InvalidDataException("Incorrect aggregate index footprint.");
        Console.WriteLine($"# capacity indexes={count} objects={count * _entries} index_cache_B={bytes}");
    }

    // Keep the entire over-capacity scan, adding one lookup after each
    // probe. Rotate the extra lookups across four widely separated packs.
    internal void InterleaveFrequentReads()
    {
        var scan = _order;
        var mixed = new (ObjectId Id, long Value)[scan.Length * 2];
        for (int i = 0; i < scan.Length; i++)
        {
            mixed[2 * i] = scan[i];
            mixed[2 * i + 1] = scan[(i + 1) % 4 * scan.Length / 4];
        }
        _order = mixed;
    }

    private static void Write(Stream stream, byte[] data)
    {
        // Blob header, zlib header, one final uncompressed DEFLATE block,
        // eight payload bytes and its big-endian Adler-32.
        Span<byte> entry = stackalloc byte[20];
        ReadOnlySpan<byte> prefix = [0x38, 0x78, 0x01, 0x01, 8, 0, 0xf7, 0xff];
        prefix.CopyTo(entry);
        data.CopyTo(entry[8..]);
        uint a = 1, b = 0;
        foreach (byte value in data)
        {
            a += value;
            b += a;
        }
        BinaryPrimitives.WriteUInt32BigEndian(entry[16..], (b << 16) | a);
        stream.Write(entry);
    }

    internal long[] Read()
    {
        var result = new long[_order.Length];
        Span<byte> data = stackalloc byte[8];
        for (int i = 0; i < _order.Length; i++)
        {
            using var obj = _reader.ReadObject(_order[i].Id);
            if (obj.Kind != GitObjectKind.Blob || obj.Length != data.Length) throw new InvalidDataException();
            obj.Content.ReadExactly(data);
            result[i] = BinaryPrimitives.ReadInt64BigEndian(data);
        }
        return result;
    }

    internal bool Check(long[] result) => result.SequenceEqual(_order.Select(p => p.Value));
}
