using System.Buffers;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace Lokad.Git;

internal static class MetadataFile
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private const int DefaultLimit = 16 * 1024;

    // Keep an open handle across the length check and read. Git replaces these files by rename.
    internal static string? Read(string path, int maxBytes = DefaultLimit)
    {
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Read(file, maxBytes);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    private static string Read(SafeFileHandle file, int maxBytes)
    {
        long length = RandomAccess.GetLength(file);
        if (length > maxBytes)
            throw new InvalidDataException("Repository metadata file exceeds the supported size.");
        Span<byte> bytes = length <= 1024 ? stackalloc byte[(int)length] : new byte[(int)length];
        ReadExactly(file, bytes, 0);
        return Decode(bytes);
    }

    // A loose ID normally fits in one short read. Confirm EOF on the
    // same handle before comparing bytes, even after a short read.
    internal static string? ReadLoose(FileInfo source, ref string? recent)
    {
        const int bufferSize = 128;
        // The earlier link check supplied a size hint. The file opened
        // here can already be a replacement of a different size.
        if (source.Length >= bufferSize)
            return Read(source.FullName)?.TrimEnd('\r', '\n', ' ', '\t');
        try
        {
            using var file = File.OpenHandle(source.FullName, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            Span<byte> bytes = stackalloc byte[bufferSize];
            int n = RandomAccess.Read(file, bytes, 0);
            if (n == bytes.Length || RandomAccess.Read(file, bytes[n..], n) != 0)
                return Read(file, DefaultLimit).TrimEnd('\r', '\n', ' ', '\t');

            var value = bytes[..n].TrimEnd("\r\n \t"u8);
            if (recent != null && Ascii.Equals(value, recent)) return recent;
            return recent = Decode(value);
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // Return the previous array only after comparing every byte from one
    // newly opened file. A rename can preserve both size and timestamp.
    // Comparison alone returns null on a change without copying the table.
    // A reused buffer must be exclusively owned and of the requested length.
    internal static byte[]? ReadSnapshot(string path, int maxBytes, byte[]? previous,
        CancellationToken token, bool compareOnly = false, Func<int, byte[]?>? reuse = null)
    {
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = RandomAccess.GetLength(file);
            if (length > maxBytes)
                throw new InvalidDataException("Repository metadata file exceeds the supported size.");
            token.ThrowIfCancellationRequested();
            if (previous?.Length != length)
            {
                if (compareOnly) return null;
                var bytes = reuse?.Invoke((int)length) ?? GC.AllocateUninitializedArray<byte>((int)length);
                ReadExactly(file, bytes, 0);
                return bytes;
            }

            byte[]? rental = null;
            Span<byte> buffer = length <= 1024 ? stackalloc byte[(int)length] :
                (rental = ArrayPool<byte>.Shared.Rent((int)Math.Min(length, 128 * 1024)));
            try
            {
                for (int offset = 0; offset < length;)
                {
                    token.ThrowIfCancellationRequested();
                    var chunk = buffer[..Math.Min(buffer.Length, previous.Length - offset)];
                    ReadExactly(file, chunk, offset);
                    if (!Matches(chunk, previous.AsSpan(offset, chunk.Length)))
                    {
                        if (compareOnly) return null;
                        var updated = GC.AllocateUninitializedArray<byte>(previous.Length);
                        previous.AsSpan(0, offset).CopyTo(updated);
                        chunk.CopyTo(updated.AsSpan(offset));
                        offset += chunk.Length;
                        ReadExactly(file, updated.AsSpan(offset), offset);
                        return updated;
                    }
                    offset += chunk.Length;
                }
                return previous;
            }
            finally
            {
                if (rental != null) ArrayPool<byte>.Shared.Return(rental);
            }
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
        }
    }

    // Both spans have the same length. On an unchanged table, check four
    // vectors per branch. No differing byte can cancel another.
    private static bool Matches(ReadOnlySpan<byte> current, ReadOnlySpan<byte> previous)
    {
        if (Vector512.IsHardwareAccelerated && current.Length >= 256)
        {
            var a = MemoryMarshal.Cast<byte, Vector512<ulong>>(current);
            var b = MemoryMarshal.Cast<byte, Vector512<ulong>>(previous);
            int i = 0;
            for (; i <= a.Length - 4; i += 4)
            {
                var x = (a[i] ^ b[i]) | (a[i + 1] ^ b[i + 1]);
                var y = (a[i + 2] ^ b[i + 2]) | (a[i + 3] ^ b[i + 3]);
                if ((x | y) != Vector512<ulong>.Zero) return false;
            }
            int consumed = i * Vector512<byte>.Count;
            current = current[consumed..];
            previous = previous[consumed..];
        }
        return current.SequenceEqual(previous);
    }

    internal static void ReadExactly(SafeFileHandle file, Span<byte> bytes, int offset)
    {
        while (!bytes.IsEmpty)
        {
            int count = RandomAccess.Read(file, bytes, offset);
            if (count == 0) throw new EndOfStreamException();
            bytes = bytes[count..];
            offset += count;
        }
    }

    internal static string Decode(ReadOnlySpan<byte> bytes)
    {
        try
        {
            var text = Utf8.GetString(bytes);
            if (text.Contains('\0'))
                throw new InvalidDataException("Unexpected null byte in repository metadata.");
            return text;
        }
        catch (DecoderFallbackException)
        {
            throw new InvalidDataException("Invalid UTF-8 in repository metadata.");
        }
    }

    internal static string? ReadPath(string file, string prefix = "")
    {
        var line = Read(file)?.TrimEnd('\r', '\n');
        if (line is null)
            return null;
        if (!line.StartsWith(prefix, StringComparison.Ordinal) || line.Length == prefix.Length ||
            line.AsSpan().ContainsAny('\r', '\n'))
            throw new InvalidDataException("Invalid Git directory pointer.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(line[prefix.Length..], Path.GetDirectoryName(file)!));
    }
}
