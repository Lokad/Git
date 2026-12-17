using System.Buffers.Binary;

namespace Lokad.Git.Benchmarks;

internal static class PackLayout
{
    private const int Names = 8 + 4 * 256;

    internal static ReadOnlySpan<byte> IndexNames(string path, GitObjectFormat format)
    {
        var index = File.ReadAllBytes(path);
        int count = BinaryPrimitives.ReadInt32BigEndian(index.AsSpan(Names - 4));
        return index.AsSpan(Names, checked(count * (format == GitObjectFormat.Sha1 ? 20 : 32)));
    }

    // The generated v2 fixture is small enough to use only 32-bit pack offsets.
    internal static (int Fixed, int Dynamic, int Deltas) Inspect(string path, GitObjectFormat format)
    {
        var pack = File.ReadAllBytes(path);
        var index = File.ReadAllBytes(Path.ChangeExtension(path, ".idx"));
        int count = BinaryPrimitives.ReadInt32BigEndian(index.AsSpan(Names - 4));
        int offsets = Names + count * ((format == GitObjectFormat.Sha1 ? 20 : 32) + 4);
        int fixedCount = 0, dynamicCount = 0, deltas = 0;
        for (int i = 0; i < count; ++i)
        {
            int p = BinaryPrimitives.ReadInt32BigEndian(index.AsSpan(offsets + i * 4));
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
