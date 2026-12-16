using System.Text;

namespace Lokad.NGit;

internal sealed class GitConfigReader(bool followIncludes)
{
    private readonly List<GitConfigEntry> _entries = [];
    private int _remainingBytes = 4 * 1024 * 1024;
    private int _remainingFiles = 256;

    internal IReadOnlyList<GitConfigEntry> Entries => _entries.AsReadOnly();

    // Git discovers the storage format from the repository config itself, never from
    // user config or included files. Return these direct settings separately.
    internal List<GitConfigEntry> Read(string path, int depth = 0)
    {
        if (depth > 10 || --_remainingFiles < 0)
            throw new InvalidDataException("Too many configuration includes.");
        var direct = new List<GitConfigEntry>();
        if (MetadataFile.Read(path, _remainingBytes) is not { } text)
            return direct;
        _remainingBytes -= Encoding.UTF8.GetByteCount(text);

        using var reader = new StringReader(text.TrimStart('\uFEFF'));
        string? section = null, subsection = null;
        while (reader.ReadLine() is { } line)
        {
            var rest = TrimIndent(line.AsSpan());
            if (rest.StartsWith("["))
                rest = TrimIndent(ReadSection(rest[1..], out section, out subsection));
            if (rest.IsEmpty || rest[0] is '#' or ';')
                continue;
            if (section is null || !char.IsAsciiLetter(rest[0]))
                throw new InvalidDataException("Expected a Git configuration setting.");

            var length = 1;
            while (length < rest.Length && IsNameCharacter(rest[length]))
                length++;
            var name = rest[..length].ToString().ToLowerInvariant();
            rest = TrimIndent(rest[length..]);
            string? value = null;
            if (!rest.IsEmpty && rest[0] is not ('#' or ';'))
            {
                if (rest[0] != '=')
                    throw new InvalidDataException("Expected an equals sign in configuration.");
                value = ReadValue(TrimIndent(rest[1..]), reader);
            }

            var entry = new GitConfigEntry(section, subsection, name, value);
            direct.Add(entry);
            _entries.Add(entry);
            if (!followIncludes || name != "path")
                continue;
            if (section == "includeif")
                throw new NotSupportedException("Conditional configuration includes are unsupported.");
            if (section == "include" && subsection is null)
            {
                if (string.IsNullOrEmpty(value))
                    throw new InvalidDataException("Missing configuration include path.");
                if (value.StartsWith("~/", StringComparison.Ordinal))
                    value = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), value[2..]);
                else if (value.StartsWith('~') || value.StartsWith("%(", StringComparison.Ordinal))
                    throw new NotSupportedException("Unsupported include path expansion.");
                Read(Path.GetFullPath(value, Path.GetDirectoryName(path)!), depth + 1);
            }
        }
        return direct;
    }

    private static bool IsNameCharacter(char c) => char.IsAsciiLetterOrDigit(c) || c == '-';

    private static ReadOnlySpan<char> TrimIndent(ReadOnlySpan<char> text) => text.TrimStart(" \t");

    private static ReadOnlySpan<char> ReadSection(
        ReadOnlySpan<char> text, out string section, out string? subsection)
    {
        var i = 0;
        while (i < text.Length && (IsNameCharacter(text[i]) || text[i] == '.'))
            i++;
        if (i == 0)
            throw new InvalidDataException("Missing configuration section name.");
        section = text[..i].ToString().ToLowerInvariant();
        subsection = null;
        if (i < text.Length && text[i] is ' ' or '\t')
        {
            text = TrimIndent(text[i..]);
            if (text.IsEmpty || text[0] != '"')
                throw new InvalidDataException("Expected a quoted configuration subsection.");
            var name = new StringBuilder();
            i = 1;
            while (i < text.Length && text[i] != '"')
            {
                if (text[i] == '\\' && ++i == text.Length)
                    throw new InvalidDataException("Invalid escape in configuration subsection.");
                name.Append(text[i++]);
            }
            i++;
            subsection = name.ToString();
        }
        else if (section.IndexOf('.') is var dot && dot >= 0)
        {
            // The deprecated [section.subsection] form folds both names to lower case.
            subsection = section[(dot + 1)..];
            section = section[..dot];
        }
        if (i >= text.Length || text[i] != ']')
            throw new InvalidDataException("Unterminated configuration section.");
        return text[(i + 1)..];
    }

    private static string ReadValue(ReadOnlySpan<char> line, StringReader reader)
    {
        var result = new StringBuilder();
        var quoted = false;
        var length = 0;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (c == '"')
            {
                quoted = !quoted;
                length = result.Length;
                continue;
            }
            if (!quoted && c is '#' or ';')
                break;
            if (c == '\\')
            {
                if (++i == line.Length)
                {
                    line = reader.ReadLine().AsSpan();
                    i = -1;
                    continue;
                }
                c = line[i] switch
                {
                    'n' => '\n',
                    't' => '\t',
                    'b' => '\b',
                    '\\' => '\\',
                    '"' => '"',
                    _ => throw new InvalidDataException("Invalid configuration escape.")
                };
            }
            else if (!quoted && c is ' ' or '\t')
            {
                result.Append(c);
                continue;
            }
            result.Append(c);
            length = result.Length;
        }
        if (quoted)
            throw new InvalidDataException("Unterminated quoted configuration value.");
        return result.ToString(0, length);
    }
}
