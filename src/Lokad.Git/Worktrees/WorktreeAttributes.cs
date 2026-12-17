using System.Buffers;

namespace Lokad.Git;

// Resolve built-in text conversion from the target index, in directory
// order. Never invoke filters or interpreters named by repository data.
internal sealed class WorktreeAttributes
{
    private sealed record Rule(WorktreePattern Pattern, string[] Attributes);
    private readonly Dictionary<string, List<Rule>> _rules;
    private readonly List<Rule> _info = [];
    private readonly bool _auto;
    private readonly bool _crlf;
    private readonly bool _ignoreCase;
    private int _budget = 4 << 20;

    internal WorktreeAttributes(Repository repo, WorktreePaths paths, Dictionary<string, GitTreeEntry> entries,
        CancellationToken token)
    {
        _ignoreCase = paths.IgnoreCase;
        _rules = new(paths.Comparer);
        GitConfigEntry? Core(string key) =>
            repo.Configuration.LastOrDefault(e => e.Section == "core" && e.Subsection == null && e.Name == key);
        if (Core("attributesfile") != null) throw new NotSupportedException("External attributes are unsupported.");
        var autocrlf = Core("autocrlf");
        bool input = autocrlf?.Value?.ToLowerInvariant() == "input";
        _auto = input || autocrlf != null && RepositoryLayout.Boolean(autocrlf.Value);
        _crlf = _auto ? !input : Core("eol")?.Value?.ToLowerInvariant() switch
        {
            "lf" => false,
            "crlf" => true,
            "native" or null => OperatingSystem.IsWindows(),
            _ => throw new InvalidDataException("Invalid core.eol.")
        };
        foreach (var (name, entry) in entries)
        {
            token.ThrowIfCancellationRequested();
            int slash = name.LastIndexOf('/');
            if (!paths.Comparer.Equals(name[(slash + 1)..], ".gitattributes") || entry.Mode == GitFileMode.GitLink)
                continue;
            using var blob = repo.OpenBlob(entry.Id, token);
            var rules = new List<Rule>();
            Load(blob, rules, token);
            _rules.Add(name[..(slash + 1)], rules);
        }
        var file = Path.Combine(repo.CommonDirectory, "info", "attributes");
        if (File.Exists(file))
        {
            if (new FileInfo(file).LinkTarget != null) throw new NotSupportedException("Linked attributes are unsupported.");
            using var stream = File.OpenRead(file);
            Load(stream, _info, token);
        }
    }

    private void Load(Stream stream, List<Rule> rules, CancellationToken token)
    {
        if (stream.Length > _budget) throw new NotSupportedException("Attributes exceed 4 MiB.");
        var data = new byte[stream.Length];
        _budget -= data.Length;
        stream.ReadExactly(data);
        using var lines = new StringReader(WorktreePaths.Utf8.GetString(data).TrimStart('\ufeff'));
        while (lines.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            line = line.TrimStart(' ', '\t');
            if (line.Length == 0 || line[0] == '#') continue;
            if (line[0] is '"' or '!' || line.StartsWith("[attr]", StringComparison.Ordinal) || line.Contains('\0'))
                throw new NotSupportedException("Unsupported attributes pattern or macro.");
            string[] fields = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length > 1)
                rules.Add(new(new WorktreePattern(fields[0], _ignoreCase), fields[1..]));
        }
    }

    internal TextConversion For(string name, CancellationToken token)
    {
        string? text = null, eol = null;
        bool filter = false, encoding = false, ident = false;
        for (int start = 0; start < name.Length;)
        {
            if (_rules.TryGetValue(name[..start], out var local)) Apply(local, name[start..]);
            int slash = name.IndexOf('/', start);
            if (slash < 0) break;
            start = slash + 1;
        }
        Apply(_info, name);
        if (filter || encoding || ident)
            throw new NotSupportedException("Checkout would require a filter, working-tree encoding or ident expansion.");
        if (text == "off" || text == null && eol == null && !_auto) return default;
        return new(text == "auto" || text == null && eol == null, eol == "crlf" || eol == null && _crlf, true);

        void Apply(List<Rule> rules, string relative)
        {
            foreach (var rule in rules)
            {
                if (!rule.Pattern.Matches(relative, false, token)) continue;
                foreach (string attr in rule.Attributes)
                {
                    bool set = attr[0] is not ('-' or '!');
                    string key = (set ? attr : attr[1..]).Split('=')[0];
                    switch (key)
                    {
                        case "text":
                        case "crlf":
                            text = attr switch
                            {
                                "text" or "crlf" => "on",
                                "text=auto" => "auto",
                                "-text" or "-crlf" => "off",
                                "!text" or "!crlf" => null,
                                "crlf=input" => "on",
                                _ => throw new NotSupportedException("Unsupported text attribute.")
                            };
                            if (attr == "crlf=input") eol = "lf";
                            break;
                        case "binary" when set: text = "off"; break;
                        case "eol":
                            eol = attr switch
                            {
                                "eol=lf" => "lf", "eol=crlf" => "crlf", "-eol" or "!eol" => null,
                                _ => throw new NotSupportedException("Unsupported eol attribute.")
                            };
                            break;
                        case "filter": filter = set; break;
                        case "working-tree-encoding": encoding = set; break;
                        case "ident": ident = set; break;
                    }
                }
            }
        }
    }
}

internal readonly record struct TextConversion(bool Automatic, bool Crlf, bool Text)
{
    internal void Checkout(Stream input, Stream output, CancellationToken token)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            bool addCr = Crlf && (!Automatic || IsText(input, buffer, token));
            bool afterCr = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int read = input.Read(buffer);
                if (read == 0) return;
                int start = 0;
                if (addCr)
                {
                    for (int i = 0; i < read; i++)
                    {
                        if (buffer[i] == 10 && !afterCr)
                        {
                            output.Write(buffer, start, i - start);
                            output.WriteByte(13);
                            start = i;
                        }
                        afterCr = buffer[i] == 13;
                    }
                }
                output.Write(buffer, start, read - start);
            }
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static bool IsText(Stream input, byte[] buffer, CancellationToken token)
    {
        long printable = 0, control = 0;
        int previous = -1;
        try
        {
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int read = input.Read(buffer);
                if (read == 0) break;
                for (int i = 0; i < read; i++)
                {
                    int value = buffer[i];
                    // Auto conversion leaves blobs with existing CRLF or bare CR intact.
                    if (value is 0 or 13) return false;
                    if (value == 127 || value < 32 && value is not (8 or 9 or 10 or 12 or 27)) control++;
                    else if (value != 10) printable++;
                    previous = value;
                }
            }
            if (previous == 26) control--;
            return control <= (printable >> 7);
        }
        finally { input.Position = 0; }
    }
}
