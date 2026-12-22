using System.Buffers;

namespace Lokad.Git;

// Resolve built-in text conversion from the target index, in directory
// order. Never invoke filters or interpreters named by repository data.
internal sealed class WorktreeAttributes
{
    private sealed record Rule(WorktreePattern Pattern, string[] Attributes);
    private readonly Dictionary<string, List<Rule>?> _rules;
    private readonly List<Rule> _info = [];
    private readonly bool _auto;
    private readonly bool _crlf;
    private readonly bool _ignoreCase;
    private readonly (Repository Repo, WorktreePaths Paths, Dictionary<string, GitTreeEntry> Index)? _working;
    private int _budget = 4 << 20;

    internal WorktreeAttributes(Repository repo, WorktreePaths paths, Dictionary<string, GitTreeEntry> entries,
        CancellationToken token, bool preferWorking = false)
    {
        _ignoreCase = paths.IgnoreCase;
        _rules = new(paths.Comparer);
        _working = preferWorking ? (repo, paths, entries) : null;
        GitConfigEntry? Core(string key) =>
            repo.Configuration.LastOrDefault(e => e.Section == "core" && e.Subsection == null && e.Name == key);
        if (Core("attributesfile") != null) throw new NotSupportedException("External attributes are unsupported.");
        var autocrlf = Core("autocrlf");
        if (preferWorking && Core("safecrlf") is { } safe && safe.Value != "warn" && RepositoryLayout.Boolean(safe.Value))
            throw new NotSupportedException("Strict core.safecrlf checks are unsupported.");
        bool input = autocrlf?.Value?.ToLowerInvariant() == "input";
        _auto = input || autocrlf != null && RepositoryLayout.Boolean(autocrlf.Value);
        _crlf = _auto ? !input : Core("eol")?.Value?.ToLowerInvariant() switch
        {
            "lf" => false,
            "crlf" => true,
            "native" or null => OperatingSystem.IsWindows(),
            _ => throw new InvalidDataException("Invalid core.eol.")
        };
        var file = Path.Combine(repo.CommonDirectory, "info", "attributes");
        if (File.Exists(file))
        {
            if (new FileInfo(file).LinkTarget != null) throw new NotSupportedException("Linked attributes are unsupported.");
            using var stream = File.OpenRead(file);
            _info = Load(stream, file, token);
        }
        // Staging and status read working rules on demand, with an index fallback.
        if (preferWorking) return;
        foreach (var (name, entry) in entries)
        {
            token.ThrowIfCancellationRequested();
            int slash = name.LastIndexOf('/');
            if (!paths.Comparer.Equals(name[(slash + 1)..], ".gitattributes") || entry.Mode == GitFileMode.GitLink)
                continue;
            using var blob = repo.OpenBlob(entry.Id, token);
            _rules.Add(name[..(slash + 1)], Load(blob, name, token));
        }
    }

    private List<Rule>? RulesFor(string prefix, CancellationToken token)
    {
        if (_rules.TryGetValue(prefix, out var rules)) return rules;
        if (_working is not { } working) return null;
        string name = prefix + ".gitattributes";
        var kind = working.Paths.Inspect(name, working.Index);
        if (kind == DiskKind.Link) throw new NotSupportedException("Linked attributes are unsupported.");
        if (kind == DiskKind.File)
        {
            using var stream = File.OpenRead(working.Paths.Full(name));
            rules = Load(stream, name, token);
        }
        else if (working.Index.TryGetValue(name, out var entry) && entry.Mode != GitFileMode.GitLink)
        {
            using var blob = working.Repo.OpenBlob(entry.Id, token);
            rules = Load(blob, name, token);
        }
        _rules.Add(prefix, rules);
        return rules;
    }

    private List<Rule> Load(Stream stream, string file, CancellationToken token)
    {
        var rules = new List<Rule>();
        if (stream.Length > _budget) throw new NotSupportedException("Attributes exceed 4 MiB.");
        var data = new byte[stream.Length];
        _budget -= data.Length;
        stream.ReadExactly(data);
        using var lines = new StringReader(WorktreePaths.DecodeRules(data, file));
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
        return rules;
    }

    internal TextConversion For(string name, CancellationToken token)
    {
        string? text = null, eol = null;
        bool filter = false, encoding = false, ident = false;
        for (int start = 0; start < name.Length;)
        {
            if (RulesFor(name[..start], token) is { } local) Apply(local, name[start..]);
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
    // Return a private, rewound snapshot only when normalization changes bytes.
    internal Stream? Clean(Stream input, Repository repo, GitTreeEntry? previous, CancellationToken token)
    {
        if (!Text) return null;
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        Stream? clean = null;
        try
        {
            clean = input.Length <= Scratch.MemoryLimit ? new MemoryStream((int)input.Length) : Scratch.CreateFile();
            bool cr = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = input.Read(buffer);
                if (count == 0) break;
                int offset = 0;
                if (cr && buffer[0] != 10) clean.WriteByte(13);
                for (int i = 1; i < count; i++)
                {
                    if (buffer[i] == 10 && buffer[i - 1] == 13)
                    {
                        clean.Write(buffer, offset, i - 1 - offset);
                        offset = i;
                    }
                }
                cr = buffer[count - 1] == 13;
                clean.Write(buffer, offset, count - offset - (cr ? 1 : 0));
            }
            if (cr) clean.WriteByte(13);
            if (clean.Length == input.Length) return null;
            clean.Position = 0;
            if (Automatic)
            {
                if (Classify(clean, buffer, token) != Content.LfText) return null;
                if (previous is { Mode: GitFileMode.Regular or GitFileMode.Executable } old)
                {
                    using var blob = repo.OpenBlob(old.Id, token);
                    if (Classify(blob, buffer, token) == Content.CrlfText) return null;
                }
            }
            var result = clean;
            clean = null;
            return result;
        }
        finally
        {
            clean?.Dispose();
            ArrayPool<byte>.Shared.Return(buffer);
            input.Position = 0;
        }
    }

    internal void Checkout(Stream input, Stream output, CancellationToken token)
    {
        byte[] buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            bool addCr = Crlf && (!Automatic || Classify(input, buffer, token) == Content.LfText);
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

    // Only existing CRLF *text* suppresses normalization on add. A binary
    // blob can contain CRLF before the byte that identifies it as binary.
    private enum Content { Binary, LfText, CrlfText }

    private static Content Classify(Stream input, byte[] buffer, CancellationToken token)
    {
        long printable = 0, control = 0;
        bool crlf = false;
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
                    if (previous == 13)
                    {
                        if (value != 10) return Content.Binary;
                        crlf = true;
                    }
                    previous = value;
                    if (value == 0) return Content.Binary;
                    if (value is 10 or 13) continue;
                    if (value == 127 || value < 32 && value is not (8 or 9 or 10 or 12 or 27)) control++;
                    else printable++;
                }
            }
            if (previous == 26) control--;
            if (previous == 13 || control > (printable >> 7)) return Content.Binary;
            return crlf ? Content.CrlfText : Content.LfText;
        }
        finally { input.Position = 0; }
    }
}
