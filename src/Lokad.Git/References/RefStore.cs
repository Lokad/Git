namespace Lokad.Git;

internal sealed partial class RefStore
{
    private const int MaxTableBytes = 32 * 1024 * 1024;
    private readonly PackedTable _table = new();

    private readonly RepositoryLayout _layout;
    private readonly string _packedPath;
    private readonly ReftableStack? _common, _private;
    private volatile string[]? _directories;

    internal RefStore(RepositoryLayout layout)
    {
        _layout = layout;
        _packedPath = Path.Combine(layout.CommonDirectory, "packed-refs");
        if (layout.ReferenceStorage == GitReferenceStorage.Reftable)
        {
            _common = new(layout.CommonDirectory, layout.Format);
            if (layout.GitDirectory != layout.CommonDirectory) _private = new(layout.GitDirectory, layout.Format);
        }
    }

    private static Dictionary<string, GitReference> Combine(Dictionary<string, GitReference> common,
        Dictionary<string, GitReference>? local)
    {
        if (local == null) return common;
        var combined = new Dictionary<string, GitReference>(StringComparer.Ordinal);
        foreach (var pair in common)
            if (!new RefName(pair.Key).IsPrivate) combined.Add(pair.Key, pair.Value);
        foreach (var pair in local)
            if (new RefName(pair.Key).IsPrivate) combined.Add(pair.Key, pair.Value);
        return combined;
    }

    internal void CheckHistoryOverrides()
    {
        if (File.Exists(Path.Combine(_layout.CommonDirectory, "info", "grafts")))
            throw new NotSupportedException("History grafts are unsupported.");

        var replacements = Path.Combine(_layout.CommonDirectory, "refs", "replace");
        if ((Directory.Exists(replacements) && Directory.EnumerateFiles(replacements)
                .Any(path => ObjectId.TryParse(Path.GetFileName(path), out _))) ||
            new Files(this).Packed.Keys.Any(name => name.StartsWith("refs/replace/", StringComparison.Ordinal)))
            throw new NotSupportedException("Replacement objects are unsupported.");
    }

    internal GitReference? Root(string name) =>
        (_private ?? _common)?.References(default).GetValueOrDefault(name);

    internal void ProtectRoots(ReferenceFiles files, HashSet<ObjectId> roots, CancellationToken token)
    {
        if ((_private ?? _common) is not { } stack) return;
        var table = stack.Lock(files, token).Table;
        foreach (var reference in table.Refs.Values)
            if (reference.Id.HasValue) roots.Add(reference.Id.Value);
        foreach (var entry in table.Logs.Values)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Old.HasValue) roots.Add(entry.Old.Value);
            if (entry.New.HasValue) roots.Add(entry.New.Value);
        }
    }

    internal GitReference? Resolve(string name)
    {
        var files = new Files(this);
        Files.Candidates candidates = default;
        var matches = files.ReadCandidates(name, candidates);
        if (matches.Length == 1 && matches[0] is { Loose: null, FirstTarget: null } &&
            !_layout.FullVerification &&
            _table.CheckRecord(_packedPath, matches[0].Target.Value, _layout.Format) is { } hit)
            return hit;
        return files.Match(name, matches);
    }

    internal string? HeadBranch()
    {
        const string prefix = "refs/heads/";
        Files.Candidates candidates = default;
        var head = new Files(this).ReadCandidates("HEAD", candidates)[0];
        if (head.Loose != null) ParseId(head.Loose, _layout.Format);
        var target = head.Target.Value;
        return target.StartsWith(prefix, StringComparison.Ordinal) ? target[prefix.Length..] : null;
    }

    internal (GitReference? From, GitReference? To) ResolvePair(string from, string to, CancellationToken token)
    {
        var files = new Files(this, token);
        Files.Candidates first = default, second = default;
        var left = files.ReadCandidates(from, first);
        if (from == to)
        {
            var match = files.Match(from, left);
            return (match, match);
        }
        var right = files.ReadCandidates(to, second);
        return (files.Match(from, left), files.Match(to, right));
    }

    internal IEnumerable<GitReference> Enumerate(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var files = new Files(this, cancellationToken);
        var names = new SortedSet<string>(Comparer<string>.Create(CompareNames));
        if (_common == null)
        {
            bool linked = _layout.GitDirectory != _layout.CommonDirectory;
            files.AddLooseNames(names, _layout.CommonDirectory, linked ? false : null);
            if (linked)
                files.AddLooseNames(names, _layout.GitDirectory, true);
            // Once pack-refs replaces the packed table it can prune all loose names it
            // covered. Retain the loose values before opening that table, including
            // symbolic targets that may be resolved after the first yield.
            files.SnapshotLoose(names);
        }
        foreach (var name in files.Packed.Keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (name.StartsWith("refs/", StringComparison.Ordinal)) names.Add(name);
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
    internal static int CompareNames(string left, string right)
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
        var path = Path.Combine(_layout.CommonDirectory, "shallow");
        if (!File.Exists(path))
            return System.Collections.Frozen.FrozenSet<ObjectId>.Empty;
        var shallow = new HashSet<ObjectId>();
        var text = MetadataFile.Read(path, MaxTableBytes).AsSpan();
        foreach (var range in text.Split('\n'))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var line = text[range].TrimEnd('\r');
            if (!line.IsEmpty)
                shallow.Add(ParseId(line, _layout.Format));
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
    private sealed class Files(RefStore store, CancellationToken token = default)
    {
        private Dictionary<string, GitReference>? _packed;
        private Dictionary<string, string>? _loose;

        internal Dictionary<string, GitReference> Packed => _packed ??= ReadPacked();

        [System.Runtime.CompilerServices.InlineArray(5)]
        internal struct Candidates
        {
            private Candidate _first;
        }

        internal readonly record struct Candidate(RefName Name, RefName Target, string? FirstTarget, string? Loose);

        internal GitReference? Resolve(RefName name) => Resolve(Follow(name, ReadLoose(name)));

        private GitReference? Resolve(Candidate candidate)
        {
            var (name, target, firstTarget, loose) = candidate;
            if (loose is not null)
                return new GitReference(name.Value, ParseId(loose, store._layout.Format), firstTarget);
            if (store._common == null && target.IsPrivate || !Packed.TryGetValue(target.Value, out var packed))
                return firstTarget is null ? null : new GitReference(name.Value, null, firstTarget);
            return firstTarget is null ? packed : new GitReference(name.Value, packed.Id, firstTarget, packed.PeeledId);
        }

        internal GitReference? Match(string name, ReadOnlySpan<Candidate> candidates)
        {
            GitReference? match = null;
            foreach (var candidate in candidates)
            {
                if (Resolve(candidate) is not { } found) continue;
                if (match is not null) throw new AmbiguousRevisionException(name);
                match = found;
            }
            return match;
        }

        private Candidate Follow(RefName name, string? loose)
        {
            string? firstTarget = null;
            var current = name;
            HashSet<RefName>? visited = null;
            while (loose is not null && loose.StartsWith("ref:", StringComparison.Ordinal))
            {
                visited ??= [];
                if (!visited.Add(current) || visited.Count > 32)
                    throw new InvalidDataException("Cyclic or excessively deep symbolic reference.");
                current = RefName.FromStorage(loose[4..].TrimStart(' ', '\t'));
                firstTarget ??= current.Value;
                loose = ReadLoose(current);
            }
            return new Candidate(name, current, firstTarget, loose);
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

        // A concurrent pack-refs publishes the table before deleting loose
        // refs. Follow all loose candidates (including symbolic targets) for
        // both names before consulting a single packed table.
        private int? _activeRoots;

        internal ReadOnlySpan<Candidate> ReadCandidates(string name, Span<Candidate> candidates)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            if (name == "@") name = "HEAD";
            if (!RefName.IsValid(name))
                throw new ArgumentException("Invalid reference name.", nameof(name));
            if (name == "FETCH_HEAD" || name == "ORIG_HEAD" && store._common == null)
            {
                var path = Path.Combine(store._layout.GitDirectory, name);
                var lines = MetadataFile.Read(path, MaxTableBytes);
                if (string.IsNullOrEmpty(lines)) return candidates[..0];
                int end = lines.AsSpan().IndexOfAny('\t', '\r', '\n');
                var key = new RefName(name);
                candidates[0] = new(key, key, null, end < 0 ? lines : lines[..end]);
                return candidates[..1];
            }
            if (name is "HEAD" or "ORIG_HEAD" || name.StartsWith("refs/", StringComparison.Ordinal))
            {
                var full = new RefName(name);
                candidates[0] = Follow(full, ReadLoose(full));
                return candidates[..1];
            }

            if (store._common != null)
            {
                for (int i = 0; i < Prefixes.Length; i++)
                {
                    var full = new RefName(Prefixes[i] + name);
                    candidates[i] = Follow(full, ReadLoose(full));
                }
                var remoteHead = new RefName(candidates[^2].Name.Value + "/HEAD");
                candidates[^1] = Follow(remoteHead, ReadLoose(remoteHead));
                return candidates;
            }

            // Only path strings survive the operation. Probe each directory
            // again on every call, including after a symlink replacement.
            var roots = store._directories ??= Directories();
            int active = _activeRoots ??= CheckRoots(roots);
            string? remote = null;
            for (int i = 0; i < roots.Length; i++)
            {
                var full = new RefName(Prefixes[i] + name);
                remote = null;
                var value = full.IsPrivate ? ReadLoose(full) :
                    (active & (1 << i)) != 0 ? ReadUnder(roots[i], name, out remote) : null;
                candidates[i] = Follow(full, value);
            }
            var head = new RefName(candidates[^2].Name.Value + "/HEAD");
            candidates[^1] = Follow(head, remote is null ? null : ReadUnder(remote, "HEAD", out _));
            return candidates;
        }

        private static readonly string[] Prefixes = ["refs/", "refs/tags/", "refs/heads/", "refs/remotes/"];

        private string[] Directories()
        {
            var paths = new string[Prefixes.Length];
            for (int i = 0; i < paths.Length; i++)
                paths[i] = Path.Join(store._layout.CommonDirectory, Prefixes[i].AsSpan(..^1));
            return paths;
        }

        private static int CheckRoots(string[] paths)
        {
            int active = 0;
            for (int i = 0; i < paths.Length; i++)
            {
                string path = paths[i];
                // Git creates refs, tags and heads at init. For these common
                // directories just reject links. A missing directory will
                // also make its child probe miss. Prune absent remotes early.
                if (OperatingSystem.IsLinux() && Prefixes[i] != "refs/remotes/")
                {
                    CheckLink(path);
                }
                else if (Attributes(path) is null) continue;
                active |= 1 << i;
            }
            return active;
        }

        internal string? ReadLoose(RefName name)
        {
            if (store._common != null)
                return Packed.GetValueOrDefault(name.Value)?.SymbolicTarget is { } target ? "ref: " + target : null;
            if (_loose is not null)
                return _loose.GetValueOrDefault(name.Value);
            return ReadUnder(name.IsPrivate ? store._layout.GitDirectory : store._layout.CommonDirectory, name.Value, out _);
        }

        private static string? ReadUnder(string path, ReadOnlySpan<char> name, out string? directory)
        {
            // Reject filesystem links at every component, including the leaf.
            directory = null;
            FileAttributes? attributes = null;
            foreach (var range in name.Split('/'))
            {
                path = Path.Join(path, name[range]);
                // A missing parent makes the leaf probe miss as well. On
                // Linux check just the link target of each intermediate
                // component, as for the roots of short-name lookups.
                if (OperatingSystem.IsLinux() && range.End.Value < name.Length)
                {
                    CheckLink(path);
                    continue;
                }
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

        private static void CheckLink(string path)
        {
            if (new FileInfo(path).LinkTarget is not null)
                throw new NotSupportedException("Filesystem links within the reference store are unsupported.");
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
            if (store._common != null)
                return Combine(store._common.References(token), store._private?.References(token));
            var path = store._packedPath;
            return HasTable(path, store._table.HasSnapshot) ? store._table.Read(path, store._layout.Format, token) : [];
        }

        internal static bool HasTable(string path, bool cached)
        {
            // On Linux readlink checks for a link without querying the file's
            // permissions. The open handles a concurrently removed table.
            if (!OperatingSystem.IsLinux() || !cached) return Attributes(path) is not null;
            CheckLink(path);
            return true;
        }
    }

    // SHA-256 names use 24 extra hex digits per object. Give both formats
    // the same allowance for ref names, with an absolute 11 MiB ceiling.
    internal static bool CacheableTable(GitObjectFormat format, int bytes, int entries) =>
        entries <= 131072 && bytes <= 8 * 1024 * 1024 + (format == GitObjectFormat.Sha256 ? 24 * entries : 0);

    private sealed class PackedTable
    {
        private sealed record Snapshot(byte[] Bytes, Dictionary<string, GitReference> References);
        private volatile Snapshot? _last;
        internal bool HasSnapshot => _last is not null;

        // Only a single fully qualified name can be answered from one
        // record. Short names need ambiguity checks and both endpoints
        // of a pair must see the same version of the entire table.
        internal GitReference? CheckRecord(string path, string name, GitObjectFormat format)
        {
            var cached = _last;
            if (cached == null || cached.Bytes.Length <= 4096 ||
                !cached.References.TryGetValue(name, out var reference))
                return null;

            var table = cached.Bytes.AsSpan();
            var record = FindRecord(table, name, 2 * format.ByteLength(), out int offset);
            if (record.IsEmpty || record.Length > 1024 || !Files.HasTable(path, cached: true)) return null;
            try
            {
                using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                if (RandomAccess.GetLength(file) != table.Length) return null;
                Span<byte> bytes = stackalloc byte[record.Length];
                MetadataFile.ReadExactly(file, bytes, offset);
                return bytes.SequenceEqual(record) ? reference : null;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }

        private static ReadOnlySpan<byte> FindRecord(ReadOnlySpan<byte> table, string name, int width, out int offset)
        {
            // Search the validated snapshot in Git's byte order. If an
            // unsorted table causes a miss, fall back to the full table.
            offset = 0;
            Span<byte> key = stackalloc byte[512];
            if (!System.Text.Encoding.UTF8.TryGetBytes(name, key, out int size)) return default;
            key = key[..size];
            int low = 0, high = table.Length;
            while (low < high)
            {
                int middle = (low + high) / 2;
                int start = table[..middle].LastIndexOf((byte)'\n') + 1;
                if (table[start] == '^' && start > low)
                    start = table[..(start - 1)].LastIndexOf((byte)'\n') + 1;
                int n = table[start..].IndexOf((byte)'\n');
                if (n <= width || table[start] == '#' || table[start + width] != ' ') return default;
                int end = start + n + 1;
                if (end < table.Length && table[end] == '^')
                {
                    int peeled = table[end..].IndexOf((byte)'\n');
                    if (peeled < 0) return default;
                    end += peeled + 1;
                }
                int order = table.Slice(start + width + 1, n - width - 1).TrimEnd((byte)'\r').SequenceCompareTo(key);
                if (order < 0) low = end;
                else if (order > 0) high = start;
                else
                {
                    // Include both delimiters and the next line's first
                    // byte, so adding a peeled ID also invalidates the hit.
                    if (start > 0) start--;
                    if (end < table.Length) end++;
                    offset = start;
                    return table[start..end];
                }
            }
            return default;
        }

        internal Dictionary<string, GitReference> Read(string path, GitObjectFormat format, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var cached = _last;
            var bytes = MetadataFile.ReadSnapshot(path, MaxTableBytes, cached?.Bytes, token);
            if (bytes is null)
            {
                _last = null;
                return [];
            }
            if (cached != null && ReferenceEquals(bytes, cached.Bytes))
                return cached.References;
            if (cached != null && bytes.Length == cached.Bytes.Length &&
                TryUpdateIds(cached, bytes, format, token) is { } updated)
            {
                _last = new Snapshot(bytes, updated);
                return updated;
            }
            var result = new Dictionary<string, GitReference>(StringComparer.Ordinal);
            GitReference? previous = null;
            var text = MetadataFile.Decode(bytes).AsSpan();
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
            // Bound both the UTF-8 data and the number of decoded entries.
            _last = CacheableTable(format, bytes.Length, result.Count) ? new Snapshot(bytes, result) : null;
            return result;
        }

        // Only reuse names when every difference is inside an existing direct ID.
        // The entire old table was validated. Rediscover line starts in that table,
        // so newlines, names, comments and peeled records cannot move unnoticed.
        private static Dictionary<string, GitReference>? TryUpdateIds(Snapshot prior, ReadOnlySpan<byte> bytes,
            GitObjectFormat format, CancellationToken token)
        {
            ReadOnlySpan<byte> old = prior.Bytes;
            int width = 2 * format.ByteLength();
            Dictionary<string, GitReference>? updated = null;
            Span<byte> digest = stackalloc byte[32];
            for (int offset = 0; offset < old.Length;)
            {
                token.ThrowIfCancellationRequested();
                int change = offset + old[offset..].CommonPrefixLength(bytes[offset..]);
                if (change == old.Length) break;
                int start = old[..change].LastIndexOf((byte)'\n') + 1;
                int space = start + width;
                if (change >= space || space >= old.Length || old[space] != ' ' ||
                    !char.IsAsciiHexDigit((char)old[start]) ||
                    Convert.FromHexString(bytes[start..space], digest, out _, out int count) != System.Buffers.OperationStatus.Done ||
                    !digest[..count].ContainsAnyExcept((byte)0))
                    return null;

                var name = old[(space + 1)..];
                int newline = name.IndexOf((byte)'\n');
                if (newline >= 0) name = name[..newline];
                var key = MetadataFile.Decode(name.TrimEnd((byte)'\r'));
                if (!prior.References.TryGetValue(key, out var reference)) return null;
                // Other operations may still be enumerating the prior dictionary.
                updated ??= new Dictionary<string, GitReference>(prior.References, StringComparer.Ordinal);
                updated[reference.Name] = reference with { Id = new ObjectId(digest[..count]) };
                offset = space;
            }
            return updated;
        }
    }
}
