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
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            long length = file.Length;
            if (length > maxBytes)
                throw new InvalidDataException("Repository metadata file exceeds the supported size.");
            var bytes = new byte[(int)length];
            file.ReadExactly(bytes);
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
