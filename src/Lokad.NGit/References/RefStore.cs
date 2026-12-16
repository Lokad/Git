namespace Lokad.NGit;

internal sealed class RefStore(RepositoryLayout layout)
{
    private const int MaxTableBytes = 32 * 1024 * 1024;

    internal GitReference? Resolve(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (name == "@")
            name = "HEAD";
        if (!RefName.IsValid(name))
            throw new ArgumentException("Invalid reference name.", nameof(name));

        var files = new Files(layout);
        if (name == "HEAD" || name.StartsWith("refs/", StringComparison.Ordinal))
            return files.Resolve(new RefName(name));

        // Read loose candidates before loading packed-refs. A concurrent pack-refs
        // publishes its new table first and only then removes the loose copies.
        var candidates = new[] { $"refs/{name}", $"refs/tags/{name}", $"refs/heads/{name}",
            $"refs/remotes/{name}", $"refs/remotes/{name}/HEAD" };
        var loose = Array.ConvertAll(candidates, c => files.ReadLoose(new RefName(c)));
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

    internal IEnumerable<GitReference> Enumerate()
    {
        var files = new Files(layout);
        var names = new SortedSet<string>(StringComparer.Ordinal);
        bool linked = layout.GitDirectory != layout.CommonDirectory;
        Files.AddLooseNames(names, layout.CommonDirectory, linked ? false : null);
        if (linked)
            Files.AddLooseNames(names, layout.GitDirectory, true);
        names.UnionWith(files.Packed.Keys);
        foreach (var name in names)
            if (files.Resolve(new RefName(name)) is { } reference)
                yield return reference;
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
    private sealed class Files(RepositoryLayout layout)
    {
        private Dictionary<string, GitReference>? _packed;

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

        internal string? ReadLoose(RefName name)
        {
            var path = name.IsPrivate ? layout.GitDirectory : layout.CommonDirectory;
            // Do not follow links in refs. A linked directory could redirect a
            // lookup outside the store, or make enumeration recurse indefinitely.
            foreach (var component in name.Value.Split('/'))
            {
                path = Path.Combine(path, component);
                if (Attributes(path) is null)
                    return null;
            }
            return File.Exists(path) ? MetadataFile.Read(path)?.TrimEnd('\r', '\n', ' ', '\t') : null;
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

        internal static void AddLooseNames(SortedSet<string> names, string root, bool? perWorktree)
        {
            var refs = Path.Combine(root, "refs");
            if (Attributes(refs) is null)
                return;
            var pending = new Stack<string>();
            pending.Push(refs);
            while (pending.TryPop(out var dir))
            {
                foreach (var path in Directory.EnumerateFileSystemEntries(dir))
                {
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
            var result = new Dictionary<string, GitReference>(StringComparer.Ordinal);
            var path = Path.Combine(layout.CommonDirectory, "packed-refs");
            if (Attributes(path) is null)
                return result;

            GitReference? previous = null;
            var text = MetadataFile.Read(path, MaxTableBytes).AsSpan();
            foreach (var range in text.Split('\n'))
            {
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
                    result[previous.Name] = previous with { PeeledId = ParseId(line[1..], layout.Format) };
                    previous = null;
                    continue;
                }
                var space = line.IndexOf(' ');
                if (space < 0)
                    throw new InvalidDataException("Malformed packed reference.");
                var id = ParseId(line[..space], layout.Format);
                var name = RefName.FromStorage(line[(space + 1)..].ToString());
                previous = new GitReference(name.Value, id);
                if (name.IsPrivate || !result.TryAdd(name.Value, previous))
                    throw new InvalidDataException("Private or duplicate packed reference.");
            }
            return result;
        }
    }
}
