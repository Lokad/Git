using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal sealed record BlobCase(string Name, int Size, bool Entropy = false, bool Loose = false,
    int Depth = 0, bool Mixed = false, Index? EditAt = null)
{
    internal static readonly BlobCase[] Cases =
    [
        new("text64k", 65536), new("entropy64k", 65536, true),
        new("text512k", 512 << 10), new("entropy512k", 512 << 10, true),
        new("looseEntropy2m", 2 << 20, true, true), new("entropy2m", 2 << 20, true),
        new("text64m", 64 << 20),
        new("ofs1", 4096, Depth: 1), new("ofs8", 4096, Depth: 8),
        new("mixed32", 4096, Depth: 32, Mixed: true),
        new("mixed8large", 256 << 10, Depth: 8, Mixed: true),
        new("mixed50text", 256 << 10, Depth: 50, Mixed: true),
        new("mixed50binary", 256 << 10, Entropy: true, Depth: 50, Mixed: true, EditAt: 0),
        new("mixed8spill", 2 << 20, Depth: 8, Mixed: true)
    ];

    internal (ObjectId Id, byte[] Bytes) Prepare(ReaderFixture fixture, bool sha256 = false, int seed = 1729)
    {
        var random = new Random(seed);
        var bytes = new byte[Size];
        if (Entropy)
            random.NextBytes(bytes);
        else
        {
            ReadOnlySpan<byte> line = "    public int GetValue() => values[0000];\n"u8;
            for (int i = 0; i < bytes.Length; i += line.Length)
            {
                var chunk = bytes.AsSpan(i, Math.Min(bytes.Length - i, line.Length));
                line[..chunk.Length].CopyTo(chunk);
                if (chunk.Length == line.Length)
                    System.Buffers.Text.Utf8Formatter.TryFormat(random.Next(1000, 10000), chunk[^7..], out _);
            }
        }

        var rows = new List<(string Id, string Type, byte[] Data)> { PackFixture.Blob(bytes, sha256) };
        var edits = new List<byte[]>();
        for (int step = 0; step < Depth; step++)
        {
            int position = (step % 4) switch
            {
                0 => 0, 1 => bytes.Length / 2, 2 => bytes.Length - 1, _ => bytes.Length / 3
            };
            int remove = step % 4 == 1 ? 0 : 1;
            byte[] insert = step % 4 == 3 ? [] : [(byte)(step + 1)];
            if (EditAt is { } location)
            {
                position = location.GetOffset(bytes.Length);
                remove = 1;
                insert = [unchecked((byte)(bytes[position] + 1))];
            }
            byte[] next = [.. bytes.AsSpan(0, position), .. insert, .. bytes.AsSpan(position + remove)];
            edits.Add(Delta(bytes.Length, next.Length, position, remove, insert));
            rows.Add(PackFixture.Blob(next, sha256));
            bytes = next;
        }
        if (Loose)
        {
            if (Depth != 0 || fixture.WriteLoose("blob", bytes) != rows[0].Id)
                throw new InvalidDataException("Invalid loose blob fixture.");
        }
        else
        {
            long previous = 0;
            PackFixture.Write(Path.Combine(fixture.DirectoryPath, "objects", "pack"), sha256, rows, (file, i) =>
            {
                long start = file.Position;
                if (i == 0) PackFixture.WriteEntry(file, 3, rows[0].Data);
                else if (Mixed && i % 2 == 0)
                    PackFixture.WriteEntry(file, 7, edits[i - 1], Convert.FromHexString(rows[i - 1].Id));
                else
                    PackFixture.WriteEntry(file, 6, edits[i - 1], Distance(start - previous));
                previous = start;
            });
        }
        var repo = Repository.Open(fixture.DirectoryPath);
        var buffer = new byte[65536];
        foreach (var row in rows)
        {
            using var obj = repo.ReadObject(ObjectId.Parse(row.Id));
            if (obj.Kind != GitObjectKind.Blob || obj.Length != row.Data.Length)
                throw new InvalidDataException("Unexpected blob metadata.");
            for (int i = 0; i < row.Data.Length; i += buffer.Length)
            {
                var span = buffer.AsSpan(0, Math.Min(row.Data.Length - i, buffer.Length));
                obj.Content.ReadExactly(span);
                if (!span.SequenceEqual(row.Data.AsSpan(i, span.Length)))
                    throw new InvalidDataException("Unexpected blob data.");
            }
        }
        return (ObjectId.Parse(rows[^1].Id), bytes);
    }

    private static byte[] Distance(long offset)
    {
        var encoded = new List<byte> { (byte)(offset & 127) };
        while ((offset >>= 7) != 0)
            encoded.Add((byte)(128 | (--offset & 127)));
        encoded.Reverse();
        return encoded.ToArray();
    }

    private static byte[] Delta(int before, int after, int position, int remove, byte[] insert)
    {
        var instructions = new List<byte>();
        SizeHeader(before);
        SizeHeader(after);
        Copy(0, position);
        if (insert.Length > 0)
        {
            instructions.Add((byte)insert.Length);
            instructions.AddRange(insert);
        }
        Copy(position + remove, before - position - remove);
        return instructions.ToArray();

        void SizeHeader(int size)
        {
            while (size >= 128)
            {
                instructions.Add((byte)(128 | (size & 127)));
                size >>= 7;
            }
            instructions.Add((byte)size);
        }

        void Copy(int start, int count)
        {
            if (count == 0) return;
            if (count > 0xffffff) throw new ArgumentOutOfRangeException(nameof(count));
            instructions.Add(0xff);
            for (int i = 0; i < 4; i++) instructions.Add((byte)(start >> (8 * i)));
            for (int i = 0; i < 3; i++) instructions.Add((byte)(count >> (8 * i)));
        }
    }
}
