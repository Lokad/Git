using System.Text;

namespace Lokad.NGit;

internal static class MetadataFile
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    // Keep an open handle across the length check and read. Git replaces these files by rename.
    internal static string? Read(string path, int maxBytes = 16 * 1024)
    {
        try
        {
            using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = RandomAccess.GetLength(file);
            if (length > maxBytes)
                throw new InvalidDataException("Repository metadata file exceeds the supported size.");
            Span<byte> bytes = length <= 1024 ? stackalloc byte[(int)length] : new byte[(int)length];
            for (int offset = 0; offset < bytes.Length;)
            {
                int count = RandomAccess.Read(file, bytes[offset..], offset);
                if (count == 0) throw new EndOfStreamException();
                offset += count;
            }
            var text = Utf8.GetString(bytes);
            if (text.Contains('\0'))
                throw new InvalidDataException("Unexpected null byte in repository metadata.");
            return text;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null;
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
