using Lokad.NGit.Fixtures;

namespace Lokad.NGit.Benchmarks;

internal static class StorageTransitions
{
    // Use observed bytes, since zlib wrapper and DEFLATE block overhead vary.
    // Each directory owns just one complete packed blob and its v2 index.
    internal static (ObjectId Id, byte[] Bytes) Prepare(ReaderFixture fixture, bool sha256,
        int seed, int target, bool entirePack)
    {
        int length = target - (entirePack ? 60 : 11);
        string directory = Path.Combine(fixture.DirectoryPath, "objects", "pack");
        for (int attempt = 0; attempt < 8; attempt++)
        {
            var bytes = new byte[length];
            new Random(seed).NextBytes(bytes);
            var row = PackFixture.Blob(bytes, sha256);
            string path = PackFixture.Write(directory, sha256, [row]);
            using var input = File.OpenRead(path);
            input.Position = 12;
            while ((input.ReadByte() & 128) != 0)
                if (input.Position == input.Length) throw new InvalidDataException("Missing pack entry.");
            int actual = checked((int)(entirePack ? input.Length : input.Length - input.Position - (sha256 ? 32 : 20)));
            if (actual == target)
                return (ObjectId.Parse(row.Id), bytes);
            input.Dispose();
            File.Delete(path);
            File.Delete(Path.ChangeExtension(path, ".idx"));
            length += target - actual;
        }
        throw new InvalidDataException("Could not generate requested compressed size.");
    }
}
