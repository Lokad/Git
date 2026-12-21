using Microsoft.Win32.SafeHandles;

namespace Lokad.Git;

internal static class FileHandleExtensions
{
    internal static void ReadExactly(this SafeFileHandle file, Span<byte> bytes, long offset)
    {
        while (!bytes.IsEmpty)
        {
            int read = RandomAccess.Read(file, bytes, offset);
            if (read == 0) throw new EndOfStreamException();
            bytes = bytes[read..];
            offset += read;
        }
    }
}
