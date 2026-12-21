namespace Lokad.Git;

internal sealed partial class RefStore
{
    private const int MaxTableBytes = 32 * 1024 * 1024;
    // Per spelling, charge the actual prefix length plus the descriptor or
    // string overhead and array entry, in UTF-16 units.
    private const int ParentPathBudget = 16 * 1024;
    private const int DirectoryOverhead = 128;
    private const int CompactOverhead = 32; // Holder and array header.
    private const int ArraySlot = 4;

    // Allow 20 bytes for the header, two for the terminator and round up
    // to eight-byte alignment on 64-bit .NET.
    private static int StringCost(int length) => (length + 11 + 3) & ~3;

    internal static (int Count, bool Compact) ParentCapacity(int levels, string path, int rootLength)
    {
        if (levels <= ParentPathBudget / (path.Length + DirectoryOverhead)) return (levels, false);

        int length = 0, end = rootLength, compact = CompactOverhead;
        for (int i = 0; i < levels; i++)
        {
            end = path.IndexOf('/', end + 1);
            length += end;
            compact += ArraySlot + StringCost(end);
            if (compact > ParentPathBudget) return (i, true);
        }
        return (levels, length + levels * DirectoryOverhead > ParentPathBudget);
    }

    private readonly PackedTable _table = new();

    private readonly RepositoryLayout _layout;
    private readonly string _packedPath;
    private readonly ReftableStack? _common, _private;
    private volatile string[]? _directories;
    // A pair often repeats both spellings. Only the caller that takes a
    // slot may use its mutable FileInfo objects. A busy slot is a miss.
    private LookupPaths? _recent, _other;
    // Remotes are often absent in packed mirrors. Probe with metadata first.
    private int _metadataProbes = RemotesBit;
    private const int RootBit = 1, TagsBit = 2, HeadsBit = 4, RemotesBit = 8, OtherBit = 16;

    private abstract class LookupPaths(string name)
    {
        internal readonly string Name = name;
        internal string? Recent;
    }

    // Created on the first repeated full name. Recheck both parent links
    // on every lookup, even when the packed result is still valid.
    private sealed class QualifiedProbes(Qualified paths)
    {
        internal readonly DirectoryInfo Root = new(paths.Root);
        internal readonly DirectoryInfo? Parent = paths.Parent is { } parent ? new(parent) : null;
        internal PackedTable.Stamp? MatchStamp;
        internal GitReference? Match;
    }

    private class Qualified(string name, string root, string? parent, FileInfo leaf, bool canUseSnapshot)
        : LookupPaths(name)
    {
        internal readonly int ParentBit = name.StartsWith("refs/heads/", StringComparison.Ordinal) ? HeadsBit :
            name.StartsWith("refs/tags/", StringComparison.Ordinal) ? TagsBit :
            name.StartsWith("refs/remotes/", StringComparison.Ordinal) ? RemotesBit : OtherBit;
        internal readonly bool CanUseSnapshot = canUseSnapshot;
        internal readonly string Root = root;
        internal readonly string? Parent = parent;
        internal readonly FileInfo Leaf = leaf;
        internal QualifiedProbes? Probes;
    }

    private sealed class NestedQualified(string name, string root, FileInfo leaf, bool canUseSnapshot,
        int levels) : Qualified(name, root, null, leaf, canUseSnapshot)
    {
        internal readonly int Levels = levels;
        internal ParentProbes Ancestors;
    }

    private class ShortNames : LookupPaths
    {
        internal readonly RefName[] Candidates = new RefName[5];
        internal readonly FileInfo[] Loose = new FileInfo[4];
        internal readonly FileInfo Remotes;
        internal DirectoryInfo[]? Parents;
        internal PackedTable.Stamp? MatchStamp;
        internal GitReference? Match;
        internal string? MatchLoose;

        internal ShortNames(string name, string[] roots) : base(name)
        {
            for (int i = 0; i < roots.Length; i++)
            {
                Candidates[i] = new RefName(Files.Prefixes[i] + name);
                Loose[i] = new FileInfo(Path.Join(roots[i], name));
            }
            Remotes = new FileInfo(roots[^1]);
            Candidates[^1] = new RefName(Candidates[^2].Value + "/HEAD");
        }
    }

    private struct ParentProbes
    {
        internal DirectoryInfo?[]? Directories;
        internal CompactParents? Compact;
        // Length of the prefix to probe with readlink. Recheck every component.
        internal int LinkChecks;
    }

    // Linux only. The caller supplies absolute, validated paths and
    // refreshes metadata before reading attributes at a new path.
    private sealed class ParentProbe : FileSystemInfo
    {
        private string? _name;
        private WeakReference<string?[]>? _previous;
        private int _previousLinks;

        public override string Name => _name ??= Path.GetFileName(FullPath);
        public override bool Exists => Attributes != (FileAttributes)(-1);
        public override void Delete() => throw new NotSupportedException();

        internal void SetPath(string path, string? name = null)
        {
            OriginalPath = FullPath = path;
            _name = name;
        }

        // A fresh reader on this thread can borrow immutable prefix strings.
        // The previous reader may now be on a different thread, clearing slots
        // after a miss. Match each component of the current path independently.
        internal int CopyPrefixes(CompactParents parents, string leaf, int offset)
        {
            if (_previous == null || !_previous.TryGetTarget(out var paths)) return 0;
            int limit = Math.Min(_previousLinks, parents.Paths.Length);
            int count = 0;
            for (; count < limit; count++)
            {
                var path = Volatile.Read(ref paths[count]);
                offset = leaf.IndexOf('/', offset + 1);
                if (path == null || !leaf.AsSpan(0, offset).SequenceEqual(path)) break;
                parents.Add(count, path);
            }
            if (count != 0) _previousLinks = 0;
            return count;
        }

        internal void RememberPrefixes(CompactParents parents, int linkChecks)
        {
            // A missing root in another spelling should leave the deep walk available.
            int count = Math.Min(linkChecks, parents.Paths.Length);
            if (count <= 1) return;
            if (_previous == null) _previous = new(parents.Paths);
            else _previous.SetTarget(parents.Paths);
            _previousLinks = count;
        }
    }

    [ThreadStatic] private static ParentProbe? _spareProbe;

    // For very deep names keep strings instead of a DirectoryInfo per prefix.
    // Attributes asks for the last component even on a miss. Keep it
    // only for the first missing directory, which we refresh on every call.
    private sealed class CompactParents(int count)
    {
        internal readonly string?[] Paths = new string?[count];
        internal string? MissingName;
        private int _remaining = ParentPathBudget - CompactOverhead - ArraySlot * count;

        internal void Add(int index, string path)
        {
            _remaining -= StringCost(path.Length);
            Paths[index] = path;
        }

        internal void RememberMissing(int index, string name)
        {
            // Descendants of a missing directory can give up their space.
            for (int j = index + 1; j < Paths.Length && Paths[j] is { } path; j++)
            {
                _remaining += StringCost(path.Length);
                Paths[j] = null;
            }
            if (_remaining >= StringCost(name.Length)) MissingName = name;
        }
    }

    private sealed class NestedShort(string name, string[] roots, int levels) : ShortNames(name, roots)
    {
        // The same prefix can exist under heads but be missing under tags.
        internal readonly ParentProbes[] Roots = new ParentProbes[roots.Length];
        internal readonly int Levels = levels;
    }

    private LookupPaths? TakePaths(string name)
    {
        var item = Volatile.Read(ref _recent);
        if (item?.Name == name && Interlocked.CompareExchange(ref _recent, null, item) == item) return item;
        item = Volatile.Read(ref _other);
        if (item?.Name == name && Interlocked.CompareExchange(ref _other, null, item) == item) return item;
        return null;
    }

    private void ReturnPaths(LookupPaths item)
    {
        if (Interlocked.Exchange(ref _recent, item) is { } prev)
            Volatile.Write(ref _other, prev);
    }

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
            new Files(this).HasReplacements())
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

    internal GitReference? Resolve(string name, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        // Only validated names enter the slots. Take exclusive ownership
        // of the mutable paths before checking for loose overrides.
        if (TakePaths(name) is { } paths)
        {
            var files = new Files(this, token);
            return paths is Qualified full ? files.MatchQualified(full) : files.MatchShort((ShortNames)paths);
        }
        return ResolveName(name, token);
    }

    private GitReference? ResolveName(string name, CancellationToken token)
    {
        var files = new Files(this, token);
        Files.Candidates candidates = default;
        var matches = files.ReadCandidates(name, candidates);
        files.CheckPacked(matches);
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
            files.CheckPacked(left);
            var match = files.Match(from, left);
            return (match, match);
        }
        var right = files.ReadCandidates(to, second);
        files.CheckPacked(left, right);
        return (files.Match(from, left), files.Match(to, right));
    }

    internal IEnumerable<GitReference> Enumerate(CancellationToken cancellationToken = default, bool tagsOnly = false)
    {
        cancellationToken.ThrowIfCancellationRequested();
        tagsOnly &= !_layout.FullVerification && _common == null;
        var files = new Files(this, cancellationToken);
        var names = new SortedSet<string>(Comparer<string>.Create(CompareNames));
        if (_common == null)
        {
            bool linked = _layout.GitDirectory != _layout.CommonDirectory;
            files.AddLooseNames(names, _layout.CommonDirectory, linked ? false : null, tagsOnly);
            if (linked && !tagsOnly)
                files.AddLooseNames(names, _layout.GitDirectory, true);
            // Once pack-refs replaces the packed table it can prune all loose names it
            // covered. Retain the loose values before opening that table, including
            // symbolic targets that may be resolved after the first yield.
            bool symbolic = files.SnapshotLoose(names);
            if (tagsOnly && symbolic)
            {
                // A symbolic tag may point to a branch or private ref.
                foreach (var reference in Enumerate(cancellationToken)) yield return reference;
                yield break;
            }
        }
        foreach (var name in files.Packed.Keys)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (name.StartsWith(tagsOnly ? "refs/tags/" : "refs/", StringComparison.Ordinal)) names.Add(name);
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

    // A pair must resolve both endpoints from the same packed-refs snapshot.
    // Loose references are probed before opening the table.
    // Keep this mutable state local to one operation. Copying it would
    // let the two endpoints load different tables.
    private struct Files(RefStore store, CancellationToken token = default)
    {
        private Dictionary<string, GitReference>? _packed;
        private PackedTable.Snapshot? _checked;
        private Dictionary<string, string>? _loose;

        internal Dictionary<string, GitReference> Packed => _packed ??= ReadPacked();

        internal bool HasReplacements()
        {
            if (store._common != null || store._layout.FullVerification)
                return Packed.Keys.Any(name => name.StartsWith("refs/replace/", StringComparison.Ordinal));
            return HasTable(store._packedPath, cached: false) &&
                store._table.HasReplacements(store._packedPath, store._layout.Format);
        }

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
            var packed = store._common == null && target.IsPrivate ? null :
                _checked != null ? _checked.GetValueOrDefault(target.Value) : Packed.GetValueOrDefault(target.Value);
            if (packed == null)
                return firstTarget is null ? null : new GitReference(name.Value, null, firstTarget);
            return firstTarget is null ? packed : new GitReference(name.Value, packed.Id, firstTarget, packed.PeeledId);
        }

        internal void CheckPacked(ReadOnlySpan<Candidate> first, ReadOnlySpan<Candidate> second = default)
        {
            if (store._layout.FullVerification || store._common != null || first.IsEmpty) return;
            if (first.Length == 1 && first[0].Loose != null && second.IsEmpty) return;
            token.ThrowIfCancellationRequested();
            _checked = store._table.CheckCandidates(store._packedPath, store._layout, token, first, second, out _packed);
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

        internal bool SnapshotLoose(IEnumerable<string> names)
        {
            bool symbolic = false;
            var values = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var name in names)
            {
                token.ThrowIfCancellationRequested();
                if (ReadLoose(new RefName(name)) is { } value)
                {
                    symbolic |= value.StartsWith("ref:", StringComparison.Ordinal);
                    values.Add(name, value);
                }
            }
            _loose = values;
            return symbolic;
        }

        // A concurrent pack-refs publishes the table before deleting loose
        // refs. Follow all loose candidates (including symbolic targets) for
        // both names before consulting a single packed table.
        private int? _activeRoots;

        internal ReadOnlySpan<Candidate> ReadCandidates(string name, Span<Candidate> candidates)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            if (name == "@") name = "HEAD";
            // Only names validated here can enter the two path slots.
            if (Volatile.Read(ref store._recent)?.Name != name &&
                Volatile.Read(ref store._other)?.Name != name && !RefName.IsValid(name))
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
                candidates[0] = Follow(full, ReadQualified(full));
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

            var roots = store._directories ??= Directories();
            ShortNames? paths = null;
            if (OperatingSystem.IsLinux())
            {
                paths = store.TakePaths(name) as ShortNames;
                if (paths == null)
                {
                    int levels = name.AsSpan().Count('/');
                    if (levels == 0) paths = new ShortNames(name, roots);
                    // The refs/ expansion of a private name uses the worktree directory.
                    else if (!RefName.IsPrivateNamespace(name))
                        paths = new NestedShort(name, roots, levels);
                }
            }
            ReadShort(name, roots, paths, candidates);
            if (paths != null) store.ReturnPaths(paths);
            return candidates;
        }

        internal GitReference? MatchShort(ShortNames paths)
        {
            Candidates candidates = default;
            var roots = store._directories!;
            // The remotes probe is allocated with the candidates.
            paths.Parents ??= [new(roots[0]), new(roots[1]), new(roots[2])];
            bool packedOnly = ReadShort(paths.Name, roots, paths, candidates, deferPacked: true);
            Candidate direct = default;
            if ((packedOnly || SingleDirect(candidates, out direct)) && !store._layout.FullVerification &&
                store._table.Settled(store._packedPath, store._layout, token, out var stamp) is { } packed)
            {
                // ReadLoose reuses a string only after comparing the fresh bytes.
                // The same ID can move between spellings under one packed stamp.
                if (!ReferenceEquals(paths.MatchStamp, stamp) || !ReferenceEquals(paths.MatchLoose, direct.Loose) ||
                    (direct.Loose is not null && paths.Match?.Name != direct.Name.Value))
                {
                    _checked = packed;
                    FillPackedCandidates(paths, candidates);
                    paths.Match = Match(paths.Name, candidates);
                    paths.MatchLoose = direct.Loose;
                    paths.MatchStamp = stamp;
                }
                var match = paths.Match;
                store.ReturnPaths(paths);
                return match;
            }
            FillPackedCandidates(paths, candidates);
            store.ReturnPaths(paths);
            CheckPacked(candidates);
            return Match(paths.Name, candidates);
        }

        // MatchShort starts with empty slots and follows every loose value.
        // Only a new match or a table check needs the other spellings.
        private static void FillPackedCandidates(ShortNames paths, Span<Candidate> candidates)
        {
            for (int i = 0; i < candidates.Length; i++)
            {
                if (candidates[i].Name.Value is not null) continue;
                var name = paths.Candidates[i];
                candidates[i] = new(name, name, null, null);
            }
        }

        private static bool SingleDirect(ReadOnlySpan<Candidate> candidates, out Candidate direct)
        {
            direct = default;
            foreach (ref readonly var candidate in candidates)
            {
                if (candidate.FirstTarget is not null) return false;
                if (candidate.Loose is null) continue;
                if (direct.Loose is not null) return false;
                direct = candidate;
            }
            return direct.Loose is not null;
        }

        private bool ReadShort(string name, string[] roots, ShortNames? paths, Span<Candidate> candidates,
            bool deferPacked = false)
        {
            // Probe each directory even on a hit to catch symlink replacements.
            int active = _activeRoots ??= CheckRoots(roots, paths);
            bool packedOnly = true;
            string? remote = null;
            for (int i = 0; i < roots.Length; i++)
            {
                var full = paths?.Candidates[i] ?? new RefName(Prefixes[i] + name);
                remote = null;
                string? value = null;
                if (paths is null && full.IsPrivate) value = ReadLoose(full);
                else if ((active & (1 << i)) != 0)
                {
                    if (paths is null) value = ReadUnder(roots[i], name, out remote);
                    else if (paths is not NestedShort nested || CheckNestedDirectories(
                        ref nested.Roots[i], roots[i], paths.Loose[i], nested.Levels))
                        value = ReadLeaf(paths, paths.Loose[i], out remote);
                }
                if (deferPacked && value is null) continue;
                if (value is not null) packedOnly = false;
                candidates[i] = value is null ? new(full, full, null, null) : Follow(full, value);
            }
            if (deferPacked && remote is null) return packedOnly;
            var head = paths?.Candidates[^1] ?? new RefName(candidates[^2].Name.Value + "/HEAD");
            candidates[^1] = Follow(head, remote is null ? null : ReadUnder(remote, "HEAD", out _));
            return packedOnly && remote is null;
        }

        internal static readonly string[] Prefixes = ["refs/", "refs/tags/", "refs/heads/", "refs/remotes/"];

        private string[] Directories()
        {
            var paths = new string[Prefixes.Length];
            for (int i = 0; i < paths.Length; i++)
                paths[i] = Path.Join(store._layout.CommonDirectory, Prefixes[i].AsSpan(..^1));
            return paths;
        }

        private int CheckRoots(string[] paths, ShortNames? cached)
        {
            if (!OperatingSystem.IsLinux())
            {
                int present = 0;
                for (int i = 0; i < paths.Length; i++)
                    if (Attributes(paths[i]) != null) present |= 1 << i;
                return present;
            }

            // Bits follow Prefixes in order. Even after pruning, check each
            // parent for links before probing any of its children.
            var parents = cached?.Parents;
            if (!CheckKnownDirectory(paths[0], parents?[0], RootBit)) return 0;
            int active = 1 << 0;
            if (CheckKnownDirectory(paths[1], parents?[1], TagsBit)) active |= 1 << 1;
            if (CheckKnownDirectory(paths[2], parents?[2], HeadsBit)) active |= 1 << 2;
            if (CheckKnownDirectory(paths[3], cached?.Remotes, RemotesBit)) active |= 1 << 3;
            return active;
        }

        internal GitReference? MatchQualified(Qualified paths)
        {
            var probes = paths.Probes ??= new(paths);
            var name = new RefName(paths.Name);
            var value = ReadQualified(paths);
            if (value is null && paths.CanUseSnapshot &&
                store._table.Settled(store._packedPath, store._layout, token, out var stamp) is { } packed)
            {
                // Each verified table has its own stamp, including for misses.
                if (!ReferenceEquals(probes.MatchStamp, stamp))
                {
                    probes.Match = packed.GetValueOrDefault(name.Value);
                    probes.MatchStamp = stamp;
                }
                var match = probes.Match;
                store.ReturnPaths(paths);
                return match;
            }

            store.ReturnPaths(paths);
            return ResolveQualified(name, value);
        }

        private GitReference? ResolveQualified(RefName name, string? value)
        {
            var candidate = Follow(name, value);
            CheckPacked(new ReadOnlySpan<Candidate>(in candidate));
            return Resolve(candidate);
        }

        private string? ReadQualified(RefName name)
        {
            if (!OperatingSystem.IsLinux() || store._common != null || _loose != null ||
                !name.Value.StartsWith("refs/", StringComparison.Ordinal))
                return ReadLoose(name);

            // Only reuse paths for a previously validated name. Every
            // lookup checks for links and refreshes the leaf if its parents exist.
            if (store.TakePaths(name.Value) is not Qualified paths)
            {
                var tail = name.Value.AsSpan(5);
                int split = tail.IndexOf('/');
                if (split <= 0) return ReadLoose(name);
                var rest = tail[(split + 1)..];
                int levels = rest.Count('/');
                bool isPrivate = name.IsPrivate;
                string root = Path.Join(isPrivate ? store._layout.GitDirectory : store._layout.CommonDirectory, "refs");
                var leaf = new FileInfo(Path.Join(root, tail));
                bool snapshot = !isPrivate && !store._layout.FullVerification;
                paths = levels == 0
                    ? new Qualified(name.Value, root, Path.Join(root, tail[..split]), leaf, snapshot)
                    : new NestedQualified(name.Value, root, leaf, snapshot, levels + 1);
            }
            var value = ReadQualified(paths);
            store.ReturnPaths(paths);
            return value;
        }

        private static bool CheckNestedDirectories(ref ParentProbes probes, string root, FileInfo leaf, int levels)
        {
            bool first = probes.Directories is null && probes.Compact is null;
            if (first)
            {
                var (count, compact) = ParentCapacity(levels, leaf.FullName, root.Length);
                if (compact) probes.Compact = new CompactParents(count);
                else probes.Directories = new DirectoryInfo?[count];
            }
            if (probes.Compact is { } paths)
                return CheckCompactParents(paths, ref probes.LinkChecks, root.Length, leaf.FullName, levels, first);

            var directories = probes.Directories!;
            for (int i = 0; i < directories.Length; i++)
            {
                var directory = directories[i];
                if (i < probes.LinkChecks)
                {
                    if (CheckExistingDirectory(directory!.FullName, directory)) continue;
                    probes.LinkChecks = i;
                    return false;
                }
                // Only build the next path once its parent exists. Start with a
                // metadata query to avoid throwing on a missing directory.
                if (directory is null)
                {
                    int start = i == 0 ? root.Length : directories[i - 1]!.FullName.Length;
                    int end = leaf.FullName.IndexOf('/', start + 1);
                    directory = directories[i] = new DirectoryInfo(leaf.FullName[..end]);
                }
                directory.Refresh();
                if (Attributes(directory) == null) return false;
                probes.LinkChecks = i + 1;
            }
            return true;
        }

        private static bool CheckCompactParents(CompactParents parents, ref int linkChecks, int offset, string leaf,
            int levels, bool first)
        {
            // Borrow once per walk. Reentrant lookups get a separate probe.
            var probe = _spareProbe ?? new ParentProbe();
            _spareProbe = null;
            try
            {
                // A match selects the link probe. Every directory is checked again.
                if (first) linkChecks = probe.CopyPrefixes(parents, leaf, offset);
                for (int i = 0; i < levels; i++)
                {
                    bool cache = i < parents.Paths.Length;
                    var path = cache ? parents.Paths[i] : null;
                    if (path is null)
                    {
                        path = leaf[..leaf.IndexOf('/', offset + 1)];
                        if (cache) parents.Add(i, path);
                    }
                    offset = path.Length;
                    if (i < linkChecks)
                    {
                        probe.SetPath(path);
                        if (CheckExistingDirectory(path, probe)) continue;
                        linkChecks = i;
                        parents.MissingName = null;
                        return false;
                    }
                    probe.SetPath(path, parents.MissingName);
                    probe.Refresh();
                    if (Attributes(probe) == null)
                    {
                        if (cache && parents.MissingName is null) parents.RememberMissing(i, probe.Name);
                        return false;
                    }
                    parents.MissingName = null;
                    linkChecks = i + 1;
                }
                return true;
            }
            finally
            {
                probe.SetPath(string.Empty);
                if (first) probe.RememberPrefixes(parents, linkChecks);
                _spareProbe = probe;
            }
        }

        private string? ReadQualified(Qualified paths)
        {
            var probes = paths.Probes;
            if (!CheckKnownDirectory(paths.Root, probes?.Root, RootBit)) return null;
            bool present = paths is NestedQualified nested
                ? CheckNestedDirectories(ref nested.Ancestors, paths.Root, paths.Leaf, nested.Levels)
                : CheckKnownDirectory(paths.Parent!, probes?.Parent, paths.ParentBit);
            return present ? ReadLeaf(paths, paths.Leaf, out _) : null;
        }

        private static string? ReadLeaf(LookupPaths paths, FileInfo file, out string? directory)
        {
            directory = null;
            file.Refresh();
            if (Attributes(file) is not { } attributes) return null;
            if ((attributes & FileAttributes.Directory) != 0)
            {
                directory = file.FullName;
                return null;
            }
            return MetadataFile.ReadLoose(file, ref paths.Recent);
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

        private static FileAttributes? Attributes(string path) => Attributes(new FileInfo(path));

        private static FileAttributes? Attributes(FileSystemInfo file)
        {
            var attributes = file.Attributes;
            if (attributes == (FileAttributes)(-1))
                return null;
            if ((attributes & FileAttributes.ReparsePoint) != 0)
                throw new NotSupportedException("Filesystem links within the reference store are unsupported.");
            return attributes;
        }

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private bool CheckKnownDirectory(string path, FileSystemInfo? parent, int bit)
        {
            // Remember which probe to use, never whether the directory exists.
            // ResolveLinkTarget throws on missing directories. Pruning heads
            // should leave both refs and tags on the cheaper link check.
            if ((Volatile.Read(ref store._metadataProbes) & bit) != 0)
            {
                parent?.Refresh();
                var attributes = parent is null ? Attributes(path) : Attributes(parent);
                if (attributes == null) return false;
                // OtherBit is shared across unrelated custom namespaces.
                if (bit != OtherBit) Interlocked.And(ref store._metadataProbes, ~bit);
                return true;
            }
            if (CheckExistingDirectory(path, parent)) return true;
            Interlocked.Or(ref store._metadataProbes, bit);
            return false;
        }

        private static bool CheckExistingDirectory(string path, FileSystemInfo? parent)
        {
            try
            {
                var target = parent is null
                    ? File.ResolveLinkTarget(path, returnFinalTarget: false)
                    : parent.ResolveLinkTarget(returnFinalTarget: false);
                if (target != null)
                    throw new NotSupportedException("Filesystem links within the reference store are unsupported.");
                return true;
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
            return false;
        }

        private static void CheckLink(string path)
        {
            if (new FileInfo(path).LinkTarget is not null)
                throw new NotSupportedException("Filesystem links within the reference store are unsupported.");
        }

        internal void AddLooseNames(SortedSet<string> names, string root, bool? perWorktree, bool tagsOnly = false)
        {
            var refs = Path.Combine(root, "refs");
            if (Attributes(refs) is null)
                return;
            if (tagsOnly)
            {
                refs = Path.Combine(refs, "tags");
                if ((Attributes(refs) & FileAttributes.Directory) != FileAttributes.Directory) return;
            }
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
}
