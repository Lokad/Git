using System.Buffers;

namespace Lokad.Git;

internal enum MergeDriver { Text, Binary, Union }

// Resolve built-in attributes from the working tree or index, in directory
// order. Never invoke filters or interpreters named by repository data.
internal sealed class WorktreeAttributes
{
    private sealed record Rule(string Line, WorktreePattern Pattern, string[] Attributes);
    private readonly Dictionary<string, List<Rule>?> _rules;
    private readonly List<Rule> _info = [];
    private readonly bool _auto;
    private readonly bool _crlf;
    private readonly bool _ignoreCase;
    private readonly Repository _repo;
    private readonly WorktreePaths _paths;
    private readonly Dictionary<string, GitTreeEntry> _index;
    private readonly bool _preferWorking;
    private const int Limit = 4 << 20;
    private int _budget = Limit;

    internal WorktreeAttributes(Repository repo, WorktreePaths paths, Dictionary<string, GitTreeEntry> entries,
        CancellationToken token, bool preferWorking = false)
    {
        _ignoreCase = paths.IgnoreCase;
        _rules = new(paths.Comparer);
        _repo = repo;
        _paths = paths;
        _index = entries;
        _preferWorking = preferWorking;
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
    }

    private List<Rule>? RulesFor(string prefix, CancellationToken token)
    {
        if (_rules.TryGetValue(prefix, out var rules)) return rules;
        string name = prefix + ".gitattributes";
        var kind = _preferWorking ? _paths.Inspect(name, _index) : DiskKind.Missing;
        if (kind == DiskKind.Link) throw new NotSupportedException("Linked attributes are unsupported.");
        if (kind == DiskKind.File)
        {
            using var stream = File.OpenRead(_paths.Full(name));
            rules = Load(stream, name, token);
        }
        else if (_index.TryGetValue(name, out var entry) && entry.Mode != GitFileMode.GitLink)
        {
            using var blob = _repo.OpenBlob(entry.Id, token);
            rules = Load(blob, name, token);
        }
        _rules.Add(prefix, rules);
        return rules;
    }

    // Only paths matching an edited rule can change conversion. Resolve
    // both complete rule stacks there, including deeper overrides.
    internal void InvalidateStats(WorktreeAttributes before, string[] edits,
        Dictionary<GitTreeEntry, IndexStat> stats, bool hard, CancellationToken token)
    {
        var changed = new Dictionary<string, List<WorktreePattern>>(_paths.Comparer);
        foreach (var name in edits)
        {
            string prefix = name[..^".gitattributes".Length];
            var old = before.RulesFor(prefix, token) ?? [];
            var current = RulesFor(prefix, token) ?? [];
            var patterns = new List<WorktreePattern>();
            for (int i = 0; i < Math.Max(old.Count, current.Count); i++)
            {
                if (i < old.Count && i < current.Count && old[i].Line == current[i].Line) continue;
                if (i < old.Count) patterns.Add(old[i].Pattern);
                if (i < current.Count) patterns.Add(current[i].Pattern);
            }
            if (patterns.Count != 0) changed.Add(prefix, patterns);
        }
        if (changed.Count == 0) return;
        // A direct reset across a rule change rechecks the bytes on disk.
        if (hard)
        {
            stats.Clear();
            return;
        }

        foreach (var (path, file) in _index)
        {
            token.ThrowIfCancellationRequested();
            if (Affected(path) && stats.ContainsKey(file) && before.For(path, token) != For(path, token))
                stats.Remove(file);
        }

        bool Affected(string path)
        {
            var lookup = changed.GetAlternateLookup<ReadOnlySpan<char>>();
            for (int start = 0; start < path.Length;)
            {
                if (lookup.TryGetValue(path.AsSpan(0, start), out var patterns))
                    foreach (var pattern in patterns)
                        if (pattern.Matches(path[start..], false, token)) return true;
                int slash = path.IndexOf('/', start);
                if (slash < 0) break;
                start = slash + 1;
            }
            return false;
        }
    }

    private static IEnumerable<string> Lines(Stream stream, string file, CancellationToken token)
    {
        var data = new byte[stream.Length];
        stream.ReadExactly(data);
        using var lines = new StringReader(WorktreePaths.DecodeRules(data, file));
        while (lines.ReadLine() is { } line)
        {
            token.ThrowIfCancellationRequested();
            line = line.TrimStart(' ', '\t');
            if (line.Length > 0 && line[0] != '#') yield return line;
        }
    }

    private List<Rule> Load(Stream stream, string file, CancellationToken token)
    {
        var rules = new List<Rule>();
        if (stream.Length > _budget) throw new NotSupportedException("Attributes exceed 4 MiB.");
        _budget -= (int)stream.Length;
        foreach (var line in Lines(stream, file, token))
        {
            if (line[0] is '"' or '!' || line.StartsWith("[attr]", StringComparison.Ordinal) || line.Contains('\0'))
                throw new NotSupportedException("Unsupported attributes pattern or macro.");
            string[] fields = line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (fields.Length > 1)
                rules.Add(new(line, new WorktreePattern(fields[0], _ignoreCase), fields[1..]));
        }
        return rules;
    }

    internal static bool IsAttributes(GitPath path) =>
        System.Text.Ascii.EqualsIgnoreCase(path.FileName.Bytes, ".gitattributes"u8);

    internal MergeDriver MergeFor(string name, CancellationToken token)
    {
        Resolve(name, token, out var attr);
        if (attr == "merge") return MergeDriver.Text;
        if (attr == "-merge") return MergeDriver.Binary;
        string? driver = attr == null ? _repo.Configuration.LastOrDefault(e =>
            e.Section == "merge" && e.Subsection == null && e.Name == "default")?.Value : attr["merge=".Length..];
        if (driver == null) return MergeDriver.Text;
        if (_repo.Configuration.Any(e => e.Section == "merge" && e.Subsection == driver && e.Name == "driver"))
            throw new NotSupportedException("External merge drivers are unsupported.");
        return driver switch
        {
            "text" => MergeDriver.Text,
            "binary" => MergeDriver.Binary,
            "union" => MergeDriver.Union,
            _ => throw new NotSupportedException($"Unsupported merge driver '{driver}'.")
        };
    }

    internal TextConversion For(string name, CancellationToken token) => Resolve(name, token, out _);

    private TextConversion Resolve(string name, CancellationToken token, out string? merge)
    {
        string? text = null, eol = null, driver = null;
        bool filter = false, encoding = false, ident = false;
        for (int start = 0; start < name.Length;)
        {
            if (RulesFor(name[..start], token) is { } local) Apply(local, name[start..]);
            int slash = name.IndexOf('/', start);
            if (slash < 0) break;
            start = slash + 1;
        }
        Apply(_info, name);
        merge = driver;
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
                        case "binary" when attr == "binary": text = "off"; driver = "-merge"; break;
                        case "merge":
                            driver = attr switch
                            {
                                "!merge" => null,
                                "merge" or "-merge" => attr,
                                _ when attr.StartsWith("merge=", StringComparison.Ordinal) => attr,
                                _ => throw new NotSupportedException("Unsupported merge attribute.")
                            };
                            break;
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
            bool cr = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int count = input.Read(buffer);
                if (count == 0) break;
                if (clean == null)
                {
                    if ((!cr || buffer[0] != 10) && buffer.AsSpan(0, count).IndexOf("\r\n"u8) < 0)
                    {
                        cr = buffer[count - 1] == 13;
                        continue;
                    }
                    clean = input.Length <= Scratch.MemoryLimit ? new MemoryStream((int)input.Length) : Scratch.CreateFile();
                    // A late first CRLF needs the unchanged prefix as well.
                    if (input.Position != count)
                    {
                        input.Position = 0;
                        cr = false;
                        continue;
                    }
                }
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
            if (clean == null) return null;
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
        byte[]? expanded = null;
        try
        {
            if (Crlf && (!Automatic || Classify(input, buffer, token) == Content.LfText))
                expanded = ArrayPool<byte>.Shared.Rent(buffer.Length * 2);
            bool afterCr = false;
            while (true)
            {
                token.ThrowIfCancellationRequested();
                int read = input.Read(buffer);
                if (read == 0) return;
                if (expanded == null)
                {
                    output.Write(buffer, 0, read);
                    continue;
                }

                // Both file creation and comparison use unbuffered streams.
                // Emit a block even when every input byte is a newline.
                int count = 0;
                foreach (byte value in buffer.AsSpan(0, read))
                {
                    if (value == 10 && !afterCr) expanded[count++] = 13;
                    expanded[count++] = value;
                    afterCr = value == 13;
                }
                output.Write(expanded, 0, count);
            }
        }
        finally
        {
            if (expanded != null) ArrayPool<byte>.Shared.Return(expanded);
            ArrayPool<byte>.Shared.Return(buffer);
        }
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
