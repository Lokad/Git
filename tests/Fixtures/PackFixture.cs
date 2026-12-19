using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Lokad.Git.Fixtures;

// Independent in-memory writer for tiny packs. An optional entry encoder lets tests
// supply deltas or malformed entries while keeping all outer checksums valid.
internal static class PackFixture
{
    internal static (string Id, string Type, byte[] Data) Blob(byte[] data, bool sha256 = false)
    {
        byte[] raw = [.. Encoding.ASCII.GetBytes(FormattableString.Invariant($"blob {data.Length}\0")), .. data];
        return (Convert.ToHexStringLower(sha256 ? SHA256.HashData(raw) : SHA1.HashData(raw)), "blob", data);
    }

    internal static string Write(string packDirectory, bool sha256,
        IReadOnlyList<(string Id, string Type, byte[] Data)> objects,
        Action<Stream, int>? writeEntry = null, bool largeOffsets = false)
    {
        using var pack = new MemoryStream();
        pack.Write("PACK"u8);
        Write32(pack, 2);
        Write32(pack, (uint)objects.Count);

        var rows = new List<(byte[] Id, uint Offset, uint Crc)>();
        for (int i = 0; i < objects.Count; i++)
        {
            var (id, type, data) = objects[i];
            var offset = (int)pack.Position;
            if (writeEntry != null)
                writeEntry(pack, i);
            else
                WriteEntry(pack, type switch
                {
                    "commit" => 1,
                    "tree" => 2,
                    "blob" => 3,
                    "tag" => 4,
                    _ => throw new ArgumentException("Unknown object type.")
                }, data);
            var entry = pack.GetBuffer().AsSpan(offset, (int)pack.Position - offset);
            rows.Add((Convert.FromHexString(id), (uint)offset, Crc32(entry)));
        }
        var checksum = AppendChecksum(pack);
        rows.Sort((a, b) => a.Id.AsSpan().SequenceCompareTo(b.Id));

        using var index = new MemoryStream();
        Write32(index, 0xff744f63);
        Write32(index, 2);
        int count = 0;
        for (int prefix = 0; prefix < 256; prefix++)
        {
            while (count < rows.Count && rows[count].Id[0] <= prefix)
                count++;
            Write32(index, (uint)count);
        }
        foreach (var row in rows)
            index.Write(row.Id);
        foreach (var row in rows)
            Write32(index, row.Crc);
        for (int i = 0; i < rows.Count; i++)
            Write32(index, largeOffsets ? 0x80000000u | (uint)i : rows[i].Offset);
        if (largeOffsets)
        {
            foreach (var row in rows)
            {
                Write32(index, 0);
                Write32(index, row.Offset);
            }
        }
        index.Write(checksum);
        AppendChecksum(index);

        Directory.CreateDirectory(packDirectory);
        var path = Path.Combine(packDirectory, "pack-" + Convert.ToHexStringLower(checksum));
        File.WriteAllBytes(path + ".pack", pack.ToArray());
        File.WriteAllBytes(path + ".idx.tmp", index.ToArray());
        File.Move(path + ".idx.tmp", path + ".idx");
        return path + ".pack";

        byte[] AppendChecksum(MemoryStream stream)
        {
            var bytes = stream.GetBuffer().AsSpan(0, (int)stream.Length);
            var hash = sha256 ? SHA256.HashData(bytes) : SHA1.HashData(bytes);
            stream.Write(hash);
            return hash;
        }
    }

    internal static void WriteEntry(Stream stream, int type, byte[] content, byte[]? baseReference = null,
        CompressionLevel level = CompressionLevel.Fastest)
    {
        int header = (type << 4) | (content.Length & 15);
        for (int remaining = content.Length >> 4; remaining != 0; remaining >>= 7)
        {
            stream.WriteByte((byte)(header | 128));
            header = remaining & 127;
        }
        stream.WriteByte((byte)header);
        if (baseReference != null)
            stream.Write(baseReference);
        using var zlib = new ZLibStream(stream, level, leaveOpen: true);
        zlib.Write(content);
    }

    private static void Write32(Stream stream, uint value)
    {
        Span<byte> bytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(bytes, value);
        stream.Write(bytes);
    }

    private static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = uint.MaxValue;
        foreach (byte value in bytes)
        {
            crc ^= value;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0u : 0xedb88320u);
        }
        return ~crc;
    }
}
