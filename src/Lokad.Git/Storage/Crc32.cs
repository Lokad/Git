namespace Lokad.Git;

// Pack indexes and reftable footers use the same reflected CRC-32.
internal static class Crc32
{
    private static readonly uint[] Table = BuildTable();

    internal static uint Append(uint crc, ReadOnlySpan<byte> bytes)
    {
        uint state = ~crc;
        foreach (byte value in bytes) state = Table[(byte)(state ^ value)] ^ (state >> 8);
        return ~state;
    }

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint i = 0; i < table.Length; i++)
        {
            uint state = i;
            for (int bit = 0; bit < 8; bit++)
                state = (state >> 1) ^ ((state & 1) == 0 ? 0 : 0xedb88320u);
            table[i] = state;
        }
        return table;
    }
}
