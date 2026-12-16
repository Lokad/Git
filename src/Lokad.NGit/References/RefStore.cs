namespace Lokad.NGit;

internal sealed class RefStore(RepositoryLayout layout)
{
    private const int MaxTableBytes = 32 * 1024 * 1024;
    private readonly PackedTable _table = new();

    internal void CheckHistoryOverrides()
    {
        if (File.Exists(Path.Combine(layout.CommonDirectory, "info", "grafts")))
            throw new NotSupportedException("History grafts are unsupported.");

        var replacements = Path.Combine(layout.CommonDirectory, "refs", "replace");
        if ((Directory.Exists(replacements) && Directory.EnumerateFiles(replacements)
                .Any(path => ObjectId.TryParse(Path.GetFileName(path), out _))) ||
            new Files(layout, _table).Packed.Keys.Any(name => name.StartsWith("refs/replace/", StringComparison.Ordinal)))
            throw new NotSupportedException("Replacement objects are unsupported.");
    }

    internal GitReference? Resolve(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name == "@")
            name = "HEAD";
        if (!RefName.IsValid(name))
            throw new ArgumentException("Invalid reference name.", nameof(name));

        var files = new Files(layout, _table);
        if (name == "HEAD" || name.StartsWith("refs/", StringComparison.Ordinal))
            return files.Resolve(new RefName(name));

        // Read loose candidates before loading packed-refs. A concurrent pack-refs
        // publishes its new table first and only then removes the loose copies.
        var candidates = new[] { $"refs/{name}", $"refs/tags/{name}", $"refs/heads/{name}",
            $"refs/remotes/{name}", $"refs/remotes/{name}/HEAD" };
        var loose = files.ReadCandidates(candidates);
        GitReference? match = null;
        for (int i = 0; i < candidates.Length; i++)
        {
            if (files.Resolve(new RefName(candidates[i]), loose[i]) is not { } found)
                continue;
            if (match is not null)
                throw new AmbiguousRevisionException(name);
            match = found;
        }
        return match;
    }

    internal IEnumerable<GitReference> Enumerate(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = new Files(layout, _table, cancellationToken);
        var names = new SortedSet<string>(Comparer<string>.Create(CompareNames));
        bool linked = layout.GitDirectory != layout.CommonDirectory;
        files.AddLooseNames(names, layout.CommonDirectory, linked ? false : null);
        if (linked)
            files.AddLooseNames(names, layout.GitDirectory, true);
        // Once pack-refs replaces the packed table it can prune all loose names it
        // covered. Retain the loose values before opening that table, including
        // symbolic targets that may be resolved after the first yield.
        files.SnapshotLoose(names);
        foreach (var name in files.Packed.Keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            names.Add(name);
        }
        foreach (var name in names)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (files.Resolve(new RefName(name)) is { } reference)
                yield return reference;
        }
    }

    // UTF-8 byte order is Unicode scalar order. The only difference from UTF-16
    // ordinal order is that supplementary characters follow all BMP characters.
    private static int CompareNames(string left, string right)
    {
        int i = left.AsSpan().CommonPrefixLength(right);
        if (i == left.Length || i == right.Length)
            return left.Length - right.Length;
        if (char.IsHighSurrogate(left[i]) && right[i] > '\udfff')
            return 1;
        if (char.IsHighSurrogate(right[i]) && left[i] > '\udfff')
            return -1;
        return left[i] - right[i];
    }

    internal bool IsShallow(ObjectId id) => ReadShallow().Contains(id);

    internal IReadOnlySet<ObjectId> ReadShallow(CancellationToken cancellationToken = default)
    {
        var path = Path.Combine(layout.CommonDirectory, "shallow");
        if (!File.Exists(path))
            return System.Collections.Frozen.FrozenSet<ObjectId>.Empty;
        var shallow = new HashSet<ObjectId>();
        var text = MetadataFile.Read(path, MaxTableBytes).AsSpan();
        foreach (var range in text.Split('\n'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = text[range].TrimEnd('\r');
            if (!line.IsEmpty)
                shallow.Add(ParseId(line, layout.Format));
        }
        return shallow;
    }

    private static ObjectId ParseId(ReadOnlySpan<char> text, GitObjectFormat format)
    {
        if (!ObjectId.TryParse(text, out var id) || id.Format != format || !text.ContainsAnyExcept('0'))
            throw new InvalidDataException("Invalid reference object ID.");
        return id;
    }

    // One packed-refs snapshot per lookup or enumeration. A subsequent operation
    // sees replacements, even when the file size and modification time are unchanged.
    private sealed class Files(RepositoryLayout layout, PackedTable table, CancellationToken token = default)
    {
        private Dictionary<string, GitReference>? _packed;
        private Dictionary<string, string>? _loose;

        internal Dictionary<string, GitReference> Packed => _packed ??= ReadPacked();

        internal GitReference? Resolve(RefName name) => Resolve(name, ReadLoose(name));

        internal GitReference? Resolve(RefName name, string? loose)
        {
            string? firstTarget = null;
            var current = name;
            HashSet<RefName>? visited = null;
            while (true)
            {
                if (loose is null)
                {
                    if (current.IsPrivate || !Packed.TryGetValue(current.Value, out var packed))
                        return firstTarget is null ? null : new GitReference(name.Value, null, firstTarget);
                    return new GitReference(name.Value, packed.Id, firstTarget, packed.PeeledId);
                }

                if (!loose.StartsWith("ref:", StringComparison.Ordinal))
                    return new GitReference(name.Value, ParseId(loose, layout.Format), firstTarget);
                visited ??= [];
                if (!visited.Add(current) || visited.Count > 32)
                    throw new InvalidDataException("Cyclic or excessively deep symbolic reference.");
                current = RefName.FromStorage(loose[4..].TrimStart(' ', '\t'));
                firstTarget ??= current.Value;
                loose = ReadLoose(current);
            }
        }

        internal void SnapshotLoose(IEnumerable<string> names)
        {
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                token.ThrowIfCancellationRequested();
                if (ReadLoose(new RefName(name)) is { } value)
                    values.Add(name, value);
            }
            _loose = values;
        }

        internal string?[] ReadCandidates(string[] names)
        {
            // Validate the shared prefix once. The last two candidates are
            // the same remote path with and without a trailing /HEAD.
            var result = new string?[names.Length];
            var root = Path.Combine(layout.CommonDirectory, "refs");
            if (Attributes(root) is null) return result;
            for (int i = 0; i < names.Length - 1; i++)
            {
                var name = new RefName(names[i]);
                if (name.IsPrivate)
                    result[i] = ReadLoose(name);
                else
                {
                    result[i] = ReadUnder(root, name.Value.AsSpan("refs/".Length), out var directory);
                    if (i == names.Length - 2 && directory is not null)
                        result[^1] = ReadUnder(directory, "HEAD", out _);
                }
            }
            return result;
        }

        internal string? ReadLoose(RefName name)
        {
            if (_loose is not null)
                return _loose.GetValueOrDefault(name.Value);
            return ReadUnder(name.IsPrivate ? layout.GitDirectory : layout.CommonDirectory, name.Value, out _);
        }

        private static string? ReadUnder(string path, ReadOnlySpan<char> name, out string? directory)
        {
            // Reject filesystem links at every component, including the leaf.
            directory = null;
            FileAttributes? attributes = null;
            foreach (var range in name.Split('/'))
            {
                path = Path.Join(path, name[range]);
                attributes = Attributes(path);
                if (attributes is null) return null;
            }
            if ((attributes & FileAttributes.Directory) != 0)
            {
                directory = path;
                return null;
            }
            return MetadataFile.Read(path)?.TrimEnd('\r', '\n', ' ', '\t');
        }

        private static FileAttributes? Attributes(string path)
        {
            var attributes = new FileInfo(path).Attributes;
            if (attributes == (FileAttributes)(-1))
                return null;
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new NotSupportedException("Filesystem links within the reference store are unsupported.");
            return attributes;
        }

        internal void AddLooseNames(SortedSet<string> names, string root, bool? perWorktree)
        {
            var refs = Path.Combine(root, "refs");
            if (Attributes(refs) is null)
                return;
            var pending = new Stack<string>();
            pending.Push(refs);
            while (pending.TryPop(out var dir))
            {
                IEnumerable<string> entries;
                try
                {
                    entries = Directory.EnumerateFileSystemEntries(dir);
                }
                catch (DirectoryNotFoundException)
                {
                    // A concurrent pack-refs can remove empty subdirectories.
                    continue;
                }
                foreach (var path in entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (Path.GetFileName(path).StartsWith('.') || path.EndsWith(".lock", StringComparison.Ordinal))
                        continue;
                    if (Attributes(path) is not { } attributes)
                        continue;
                    var name = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        if (perWorktree is null || new RefName(name + "/").IsPrivate == perWorktree)
                            pending.Push(path);
                        continue;
                    }
                    if (RefName.FromStorage(name).IsPrivate == perWorktree || perWorktree is null)
                        names.Add(name);
                }
            }
        }

        private Dictionary<string, GitReference> ReadPacked()
        {
            var path = Path.Combine(layout.CommonDirectory, "packed-refs");
            var text = Attributes(path) is null ? null : MetadataFile.Read(path, MaxTableBytes);
            return table.Parse(text, layout.Format, token);
        }
    }

    private sealed class PackedTable
    {
        private sealed record Snapshot(string Text, Dictionary<string, GitReference> References);
        private volatile Snapshot? _last;

        internal Dictionary<string, GitReference> Parse(string? contents, GitObjectFormat format, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // Always read current bytes. Matching size and timestamp alone
            // cannot distinguish two versions of packed-refs.
            if (_last is { } cached && cached.Text == contents)
                return cached.References;
            var result = new Dictionary<string, GitReference>(StringComparer.Ordinal);
            GitReference? previous = null;
            var text = contents.AsSpan();
            foreach (var range in text.Split('\n'))
            {
                token.ThrowIfCancellationRequested();
                var line = text[range].TrimEnd('\r');
                if (line.IsEmpty || line[0] == '#')
                {
                    previous = null;
                    continue;
                }
                if (line[0] == '^')
                {
                    if (previous is null)
                        throw new InvalidDataException("Unexpected peeled reference.");
                    result[previous.Name] = previous with { PeeledId = ParseId(line[1..], format) };
                    previous = null;
                    continue;
                }
                var space = line.IndexOf(' ');
                if (space < 0)
                    throw new InvalidDataException("Malformed packed reference.");
                var id = ParseId(line[..space], format);
                var name = RefName.FromStorage(line[(space + 1)..].ToString());
                previous = new GitReference(name.Value, id);
                if (name.IsPrivate || !result.TryAdd(name.Value, previous))
                    throw new InvalidDataException("Private or duplicate packed reference.");
            }
            if (contents is { Length: <= 65536 })
                _last = new Snapshot(contents, result);
            return result;
        }
    }
}
