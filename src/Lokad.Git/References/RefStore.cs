using System.Buffers.Binary;
using System.Runtime.Intrinsics;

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

    internal GitReference? Resolve(string name)
    {
        // Only validated names enter the slots. Take exclusive ownership
        // of the mutable paths before checking for loose overrides.
        if (TakePaths(name) is { } paths)
        {
            var files = new Files(this);
            return paths is Qualified full ? files.MatchQualified(full) : files.MatchShort((ShortNames)paths);
        }
        return ResolveName(name);
    }

    private GitReference? ResolveName(string name)
    {
        var files = new Files(this);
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
                store._table.Settled(store._packedPath, store._layout, out var stamp) is { } packed)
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
                store._table.Settled(store._packedPath, store._layout, out var stamp) is { } packed)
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

    // SHA-256 names use 24 extra hex digits per object. Give both formats
    // the same allowance for ref names, with an absolute 11 MiB ceiling.
    internal static bool CacheableTable(GitObjectFormat format, int bytes, int entries) =>
        entries <= 131072 && bytes <= 8 * 1024 * 1024 + (format == GitObjectFormat.Sha256 ? 24 * entries : 0);

    private static readonly System.Buffers.SearchValues<byte> SimpleTail =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_"u8);

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    internal static bool IsSimplePackedSuffix(ReadOnlySpan<byte> tail)
    {
        if (tail.Length != sizeof(ulong)) return false;
        if (!Vector128.IsHardwareAccelerated) return !tail.ContainsAnyExcept(SimpleTail);

        // Broadcast exactly eight bytes. Case folding maps both ASCII
        // alphabets to a-z. Unsigned subtraction sends values below each
        // range past its upper bound.
        var bytes = Vector128.Create(BinaryPrimitives.ReadUInt64LittleEndian(tail)).AsByte();
        var folded = bytes | Vector128.Create((byte)0x20);
        var letters = Vector128.LessThanOrEqual(folded - Vector128.Create((byte)'a'), Vector128.Create((byte)25));
        var digits = Vector128.LessThanOrEqual(bytes - Vector128.Create((byte)'0'), Vector128.Create((byte)9));
        var marks = Vector128.Equals(bytes, Vector128.Create((byte)'-')) |
            Vector128.Equals(bytes, Vector128.Create((byte)'_'));
        return (letters | digits | marks) == Vector128<byte>.AllBitsSet;
    }

    private sealed class PackedTable
    {
        // A newly scanned table is eligible for reuse until the first
        // lookup or byte comparison. Publication and reuse are mutually
        // exclusive. A published buffer stays immutable for all readers.
        internal sealed class Validated(string path, GitObjectFormat format, byte[] bytes, int start, int count)
        {
            internal readonly string Path = path;
            internal readonly GitObjectFormat Format = format;
            internal readonly int Start = start;
            internal readonly int Count = count;
            private byte[]? _bytes = bytes;
            private bool _published = bytes.Length < LargeTableBytes;
            internal volatile bool Retain;

            internal byte[]? Publish(bool reading)
            {
                lock (this)
                {
                    if (_published) return _bytes;
                    _published = true;
                    if (reading)
                    {
                        int reads = Volatile.Read(ref _skipRecycling);
                        if (reads < MaxSkippedOpens)
                            Interlocked.CompareExchange(ref _skipRecycling, reads + 1, reads);
                    }
                    if (_bytes != null) Remember(this);
                    return _bytes;
                }
            }

            // Comparing layouts must not make an unclaimed buffer immutable.
            internal byte[]? PublishedBytes()
            {
                lock (this) return _published ? _bytes : null;
            }

            internal byte[]? TakeUnused(int length)
            {
                lock (this)
                {
                    if (_published || _bytes?.Length != length) return null;
                    var buffer = _bytes;
                    _bytes = null;
                    return buffer;
                }
            }
        }

        internal sealed class Snapshot(byte[] bytes, Dictionary<string, GitReference>? references,
            int sortedStart, GitObjectFormat format)
        {
            private readonly Validated? _validated;

            internal Snapshot(Validated table, byte[] data) : this(data, null, table.Start, table.Format) =>
                _validated = table;

            internal readonly byte[] Bytes = bytes;
            internal readonly Dictionary<string, GitReference>? References = references;
            internal readonly int SortedStart = sortedStart;
            internal volatile Stamp? Stamp;
            internal SnapshotPaths? Paths;
            internal long Retry = Environment.TickCount64 + StampLifetime;
            internal int Lookups;

            // A lookup can try five spellings per endpoint. Keep a bounded
            // set of results, including misses, for the immutable byte table.
            private sealed record Match(string Name, GitReference? Value);
            private readonly Match?[]? _matches = references == null ? new Match?[32] : null;

            internal GitReference? GetValueOrDefault(string name)
            {
                if (References != null) return References.GetValueOrDefault(name);
                var matches = _matches!;
                int slot = name.GetHashCode() & (matches.Length - 1);
                for (int i = 0; i < matches.Length; i++)
                {
                    var match = Volatile.Read(ref matches[slot]);
                    if (match == null) break;
                    if (match.Name == name) return match.Value;
                    slot = (slot + 1) & (matches.Length - 1);
                }

                int width = 2 * format.ByteLength();
                var record = FindRecord(Bytes, name, width, SortedStart, out _, out bool hit);
                // The record includes the preceding newline and any peel.
                var value = hit ? Decode(record[1..], name, out _) : null;
                if (value != null && value.Name != name) return null;
                Volatile.Write(ref matches[slot], new Match(name, value));
                return value;
            }

            // Only for validated sorted records, with a final LF on every line.
            private GitReference Decode(ReadOnlySpan<byte> record, string? name, out int length)
            {
                int width = 2 * format.ByteLength();
                int end = record.IndexOf((byte)'\n');
                // A query containing an unpaired surrogate can encode to the
                // same bytes as a stored replacement character.
                if (name == null || !System.Text.Ascii.IsValid(name))
                    name = MetadataFile.Decode(record[(width + 1)..end].TrimEnd((byte)'\r'));
                var id = ObjectId.FromHeader(record[..width], format);
                length = end + 1;
                ObjectId? peeled = null;
                if (length < record.Length && record[length] == '^')
                {
                    peeled = ObjectId.FromHeader(record.Slice(length + 1, width), format);
                    length += record[length..].IndexOf((byte)'\n') + 1;
                }
                return new GitReference(name, id, PeeledId: peeled);
            }

            internal Dictionary<string, GitReference> Materialize(CancellationToken token)
            {
                var result = new Dictionary<string, GitReference>(_validated!.Count, StringComparer.Ordinal);
                for (int position = SortedStart; position < Bytes.Length;)
                {
                    token.ThrowIfCancellationRequested();
                    var reference = Decode(Bytes.AsSpan(position), null, out int length);
                    result.Add(reference.Name, reference);
                    position += length;
                }
                return result;
            }
        }

        internal sealed class SnapshotPaths(string path, string directory)
        {
            internal readonly FileInfo Table = new(path);
            internal readonly DirectoryInfo Parent = new(directory);
        }

        private const int StampLifetime = 1000;

        // File creation times can match even after replacement. Git's
        // rename also changes the timestamp of the containing directory.
        internal sealed record Stamp(DateTime Written, DateTime Created, DateTime DirectoryTime, long Expires);

        private static bool IsStable(Snapshot cached, string path, string directory, CancellationToken token)
        {
            if (!OperatingSystem.IsLinux() || cached.SortedStart == 0) return false;
            var stamp = cached.Stamp;
            long now = Environment.TickCount64;
            if (stamp == null)
            {
                if (now < Volatile.Read(ref cached.Retry)) return false;
                // Amortize a full comparison across frequent lookups. A
                // single name in a large table only needs a few records.
                if (Interlocked.Increment(ref cached.Lookups) <= cached.Bytes.Length / 16384) return false;
            }
            else if (now >= stamp.Expires)
            {
                cached.Stamp = null;
                return false;
            }
            // Refresh both entries while we have exclusive use of them.
            var paths = Interlocked.Exchange(ref cached.Paths, null) ?? new SnapshotPaths(path, directory);
            var file = paths.Table;
            file.Refresh();
            if ((file.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0 ||
                file.Length != cached.Bytes.Length) return false;
            var written = file.LastWriteTimeUtc;
            var created = file.CreationTimeUtc;
            paths.Parent.Refresh();
            if ((paths.Parent.Attributes & FileAttributes.ReparsePoint) != 0) return false;
            var parent = paths.Parent.LastWriteTimeUtc;
            Volatile.Write(ref cached.Paths, paths);
            if (stamp != null && stamp.Written == written && stamp.Created == created &&
                stamp.DirectoryTime == parent) return true;

            return ConfirmStamp(cached, path, token, stamp, now, written, created, parent);
        }

        private static bool ConfirmStamp(Snapshot cached, string path, CancellationToken token, Stamp? stamp,
            long now, DateTime written, DateTime created, DateTime parent)
        {
            // Recheck the relevant records while a table is changing.
            // Avoid a full comparison per request on a busy repository.
            Volatile.Write(ref cached.Retry, now + StampLifetime);
            Interlocked.Exchange(ref cached.Lookups, 0);
            cached.Stamp = null;
            if (stamp != null) return false;
            var cutoff = DateTime.UtcNow.AddMilliseconds(-StampLifetime);
            if (written >= cutoff || created >= cutoff || parent >= cutoff ||
                parent.Ticks % TimeSpan.TicksPerSecond == 0) return false;

            // Confirm all bytes after sampling the stamps before trusting
            // them for a future lookup. A rename can race this read.
            if (MetadataFile.ReadSnapshot(path, MaxTableBytes, cached.Bytes, token, compareOnly: true) == null)
                return false;
            cached.Stamp = new Stamp(written, created, parent, now + StampLifetime);
            return true;
        }

        private volatile Snapshot? _last;
        private volatile Validated? _unread;
        internal bool HasSnapshot => _last != null || _unread != null;

        // Only the first reader of a new large table takes this lock.
        // Later lookups use the published snapshot directly.
        private Snapshot? FirstRead(CancellationToken token, bool lookup)
        {
            lock (this)
            {
                if (_unread is not { } table) return _last;
                if (table.Publish(reading: true) is { } bytes)
                    _last = new Snapshot(table, bytes);
                else if (lookup && Files.HasTable(table.Path, cached: true))
                {
                    // Another open reclaimed the buffer. Restore a sorted
                    // snapshot for lookup. Enumeration reads the entire file
                    // anyway. This private copy never enters the shared cache.
                    var data = MetadataFile.ReadSnapshot(table.Path, MaxTableBytes, null, token);
                    if (data != null && ValidateTable(table.Path, table.Format, data) is { } current)
                        _last = new Snapshot(current, data);
                }
                _unread = null;
                return _last;
            }
        }

        internal Snapshot? Settled(string path, RepositoryLayout layout, out Stamp? stamp)
        {
            var cached = _last;
            if (cached?.Stamp is { } current && IsStable(cached, path, layout.CommonDirectory, default))
            {
                stamp = current;
                return cached;
            }
            stamp = null;
            return null;
        }

        internal Snapshot? CheckCandidates(string path, RepositoryLayout layout, CancellationToken token,
            ReadOnlySpan<Files.Candidate> first, ReadOnlySpan<Files.Candidate> second,
            out Dictionary<string, GitReference>? changes)
        {
            changes = null;
            var cached = _unread == null ? _last : FirstRead(token, lookup: true);
            if (cached == null) return null;
            if (IsStable(cached, path, layout.CommonDirectory, token)) return cached;
            if (cached.Bytes.Length <= 4096) return null;
            var format = layout.Format;
            var table = cached.Bytes.AsSpan();
            // On an unsorted table only exact hits are conclusive.
            // Both qualified endpoints can hit on the same handle.
            // Short names still need proof that other spellings are absent.
            bool single = first.Length == 1 && second.IsEmpty;
            int records = single && cached.References != null ? 0 : cached.SortedStart;
            if (records == 0 && !single && (first.Length != 1 || second.Length != 1)) return null;
            Span<(int Start, int End)> ranges = stackalloc (int, int)[1 + first.Length + second.Length];
            int count = 0;
            if (records != 0 && !single) ranges[count++] = (0, records);
            for (int i = 0; i < first.Length + second.Length; i++)
            {
                var candidate = i < first.Length ? first[i] : second[i - first.Length];
                if (candidate.Loose != null || candidate.Target.IsPrivate) continue;
                string name = candidate.Target.Value;
                var record = FindRecord(table, name, 2 * format.ByteLength(), records, out int offset, out bool hit);
                if (record.IsEmpty || record.Length > 1024 || (!hit && cached.References?.ContainsKey(name) == true))
                    return null;
                // Only absence needs the sorted header for a single qualified name.
                if (single && !hit) ranges[count++] = (0, records);
                int end = offset + record.Length;
                // Adjacent candidates often occupy the very same records.
                int j = 0;
                for (; j < count; j++)
                {
                    var r = ranges[j];
                    if (end < r.Start || offset > r.End) continue;
                    ranges[j] = (Math.Min(offset, r.Start), Math.Max(end, r.End));
                    break;
                }
                if (j == count) ranges[count++] = (offset, end);
            }
            if (count == 0 || !Files.HasTable(path, cached: true)) return null;
            try
            {
                using var file = File.OpenHandle(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
                if (RandomAccess.GetLength(file) != table.Length) return null;
                Dictionary<string, GitReference>? updated = null;
                Span<byte> bytes = stackalloc byte[2048];
                foreach (var (start, end) in ranges[..count])
                {
                    if (end - start > bytes.Length) return null;
                    var actual = bytes[..(end - start)];
                    MetadataFile.ReadExactly(file, actual, start);
                    if (actual.SequenceEqual(table[start..end])) continue;
                    // If only direct IDs moved, retain just the names that
                    // this lookup will consult. Never mutate the snapshot.
                    if (updated == null)
                    {
                        updated = new Dictionary<string, GitReference>(StringComparer.Ordinal);
                        Select(cached, first, updated);
                        Select(cached, second, updated);
                    }
                    if (TryUpdateIds(cached, actual, format, token, start, updated) == null)
                        return null;
                }
                changes = updated;
                return updated == null ? cached : null;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return null;
            }
        }

        private static void Select(Snapshot cached, ReadOnlySpan<Files.Candidate> candidates,
            Dictionary<string, GitReference> matches)
        {
            foreach (var candidate in candidates)
                if (cached.GetValueOrDefault(candidate.Target.Value) is { } reference)
                    matches[reference.Name] = reference;
        }

        private static ReadOnlySpan<byte> FindRecord(ReadOnlySpan<byte> table, string name, int width,
            int records, out int offset, out bool hit)
        {
            // Search the validated snapshot in Git's byte order.
            hit = false;
            offset = 0;
            Span<byte> key = stackalloc byte[512];
            if (!System.Text.Encoding.UTF8.TryGetBytes(name, key, out int size)) return default;
            key = key[..size];
            int low = records, high = table.Length;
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
                    hit = true;
                    return table[start..end];
                }
            }
            // In a sorted table a missing name belongs between two
            // adjacent records, or before the first or after the last.
            // Check the previous record (including its peeled ID)
            // and the next name. The latter's peeled ID is irrelevant.
            if (records == 0 || low != high) return default;
            int from = low, to = low;
            if (low > records)
            {
                from = table[..(low - 1)].LastIndexOf((byte)'\n') + 1;
                if (table[from] == '^' && from > records)
                    from = table[..(from - 1)].LastIndexOf((byte)'\n') + 1;
                if (from < records || table[from] == '#') return default;
                from--;
            }
            if (low < table.Length)
            {
                int newline = table[low..].IndexOf((byte)'\n');
                if (newline <= width || table[low] == '#') return default;
                to = low + newline + 1;
            }
            offset = from;
            return table[from..to];
        }

        // Keep two candidates for buffer reuse until publication. A race
        // or collection can cost another validating scan.
        private static readonly WeakReference<Validated> Recent = new(null!);
        private static readonly WeakReference<Validated> Other = new(null!);

        // Published buffers are immutable. More readers can share them
        // without delaying reuse of unclaimed buffers on unrelated opens.
        private static readonly WeakReference<Validated>[] Published =
            Enumerable.Range(0, 16).Select(_ => new WeakReference<Validated>(null!)).ToArray();

        private static void Remember(Validated table)
        {
            // Replace the same path or fill a collected slot first. When
            // full, eviction by path hash avoids flushing the whole set
            // when cycling through one more repository than fits.
            int home = table.Path.GetHashCode() & (Published.Length - 1);
            int vacant = -1;
            for (int i = 0; i < Published.Length; i++)
            {
                int slot = (home + i) & (Published.Length - 1);
                if (!Published[slot].TryGetTarget(out var existing))
                {
                    if (vacant < 0) vacant = slot;
                }
                else if (existing.Path == table.Path && existing.Format == table.Format)
                {
                    Published[slot].SetTarget(table);
                    return;
                }
            }
            Published[vacant < 0 ? home : vacant].SetTarget(table);
        }

        private static Validated? FindValidated(string path, GitObjectFormat format)
        {
            if (Recent.TryGetTarget(out var table) && table.Path == path && table.Format == format)
                return table;
            if (Other.TryGetTarget(out table) && table.Path == path && table.Format == format)
                return table;
            int home = path.GetHashCode() & (Published.Length - 1);
            for (int i = 0; i < Published.Length; i++)
            {
                var weak = Published[(home + i) & (Published.Length - 1)];
                if (weak.TryGetTarget(out table) && table.Path == path && table.Format == format) return table;
            }
            return null;
        }

        private static Validated? ValidateTable(string path, GitObjectFormat format, byte[] bytes)
        {
            int start = SortedStart(bytes);
            return bytes.Length > 4096 && start != 0 && ValidateSorted(bytes, start, format, out int count)
                ? new Validated(path, format, bytes, start, count) : null;
        }

        // For each first read of a large table, skip one recycling attempt
        // so batches of opens followed by reads need only one scan per table.
        // This bounded estimate can miss racing changes. Only the lock on
        // the validated table decides buffer ownership.
        private static int _skipRecycling;
        private const int MaxSkippedOpens = 64;
        private const int LargeTableBytes = 85_000;

        // A path hash is only a hint for choosing a buffer. A collision
        // cannot select a table for lookup or bypass byte comparison.
        [ThreadStatic] private static int _lastDonorHash;
        [ThreadStatic] private static bool _reopenedDonor;

        private static bool AlternatingPair(string path, bool known)
        {
            // If two successive opens want the buffers we just reclaimed,
            // give both paths a slot again instead of retaining a stale one.
            bool reopened = !known && _lastDonorHash != 0 && _lastDonorHash == path.GetHashCode();
            bool pair = reopened && _reopenedDonor;
            _reopenedDonor = reopened && !pair;
            if (known || pair) _lastDonorHash = 0;
            return pair;
        }

        private static byte[]? TakeUnused(int length)
        {
            if (length < LargeTableBytes) return null;
            int reads = Volatile.Read(ref _skipRecycling);
            if (reads > 0)
            {
                Interlocked.CompareExchange(ref _skipRecycling, reads - 1, reads);
                return null;
            }
            if (!Other.TryGetTarget(out var older)) return null;

            // Always recycling the oldest buffer evicts every table before
            // its next use in a rotation. After a successful donation, keep
            // one candidate for comparison and recycle the newer one.
            if ((older.Retain || _lastDonorHash != 0) && Recent.TryGetTarget(out var newer) &&
                newer.TakeUnused(length) is { } buffer)
            {
                older.Retain = true;
                Recent.SetTarget(older);
                _lastDonorHash = newer.Path.GetHashCode();
                return buffer;
            }
            var reused = older.TakeUnused(length);
            _lastDonorHash = reused == null ? 0 : older.Path.GetHashCode();
            return reused;
        }

        internal bool HasReplacements(string path, GitObjectFormat format)
        {
            var previous = FindValidated(path, format);
            bool pair = AlternatingPair(path, previous != null);
            var published = previous?.Publish(reading: false);
            // ReadSnapshot returns the original array only after comparing
            // every byte on one newly opened handle.
            var bytes = MetadataFile.ReadSnapshot(path, MaxTableBytes, published, default,
                reuse: published == null && !pair ? TakeUnused : null);
            if (bytes == null) return false;
            var table = ReferenceEquals(bytes, published) ? previous : ValidateTable(path, format, bytes);
            if (table == null)
                return Parse(bytes, format, default).Keys.Any(name => name.StartsWith("refs/replace/", StringComparison.Ordinal));

            // File stamps and lookup results belong to a single reader.
            // Delay their allocation until the first read of a large table.
            if (bytes.Length < LargeTableBytes)
                _last = new Snapshot(table, bytes);
            else
                _unread = table;
            if (table != previous)
            {
                if (Recent.TryGetTarget(out var recent) && recent.Path != path)
                    Other.SetTarget(recent);
                Recent.SetTarget(table);
            }
            return false;
        }

        // Keep the AVX2 ID check separate from the precompiled span helpers.
        // Inlining it into the scan is costly on .NET 10 with ReadyToRun.
#if NET10_0
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        private static void ValidateId(ReadOnlySpan<byte> id, GitObjectFormat format) =>
            ObjectId.ValidateHeader(id, format);

        private static readonly System.Buffers.SearchValues<byte> SimpleName =
            System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_/"u8);

        private static readonly System.Buffers.SearchValues<byte> DottedName =
            System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_/."u8);

        // For common namespaces the ASCII subset rules out all special
        // sequences except these. Defer any .lock to RefName so it can
        // distinguish a forbidden component suffix from e.g. .lock-file.
        private static bool IsValidDottedName(ReadOnlySpan<byte> name) =>
            !name.ContainsAnyExcept(DottedName) && name[^1] != '.' && name[^1] != '/' &&
            name.IndexOf("//"u8) < 0 && name.IndexOf("/."u8) < 0 &&
            name.IndexOf(".."u8) < 0 && name.IndexOf(".lock"u8) < 0;

        private static bool IsCommonName(ReadOnlySpan<byte> name) =>
            name.StartsWith("refs/remotes/"u8) || name.StartsWith("refs/heads/"u8) || name.StartsWith("refs/tags/"u8);

        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static uint SimpleStopMask(Vector256<byte> bytes)
        {
            var folded = bytes | Vector256.Create((byte)0x20);
            var letters = Vector256.LessThanOrEqual(folded - Vector256.Create((byte)'a'), Vector256.Create((byte)25));
            var digits = Vector256.LessThanOrEqual(bytes - Vector256.Create((byte)'0'), Vector256.Create((byte)9));
            var marks = Vector256.Equals(bytes, Vector256.Create((byte)'-')) |
                Vector256.Equals(bytes, Vector256.Create((byte)'_'));
            var separators = Vector256.Equals(bytes, Vector256.Create((byte)'/'));

            // Stop at the first other byte or second consecutive slash.
            // Bytes from the following record cannot affect that position.
            uint slashes = separators.ExtractMostSignificantBits();
            return ~(letters | digits | marks | separators).ExtractMostSignificantBits() | (slashes & (slashes << 1));
        }

        // Check a short name and find its newline in one pass. Include the
        // last slash of refs/tags/ so an empty first component is visible.
        // Inlining this into the scan slows fixed-width runs on .NET 10.
#if NET10_0
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
#endif
        private static bool TrySimpleLength(ReadOnlySpan<byte> line, out int length)
        {
            length = 0;
            const int start = 9;
            if (!Vector256.IsHardwareAccelerated || line.Length < start + Vector256<byte>.Count) return false;
            var bytes = Vector256.Create(line.Slice(start, Vector256<byte>.Count));
            uint stop = SimpleStopMask(bytes);
            if (stop == 0) return false;
            length = start + System.Numerics.BitOperations.TrailingZeroCount(stop);
            return line[length] == '\n' && line[length - 1] != '/' && IsCommonName(line);
        }

        // Cover the longest common namespace, refs/remotes/. Include
        // its final byte in the scan so a doubled slash cannot straddle it.
        private const int PrefixLength = 13;
        private const int ScanStart = PrefixLength - 1;
        private const int ScanBytes = ScanStart + 32;

        private static bool ConsumeUneven(ref ReadOnlySpan<byte> remaining, GitObjectFormat format, int width,
            ref int end, ref int count)
        {
            int start = width + 1;
            var previous = remaining[start..];
            var prefix = previous[..PrefixLength];
            var prior = Vector256.Create(previous.Slice(ScanStart, Vector256<byte>.Count));
            while (remaining.Length - end - 1 >= start + ScanBytes)
            {
                var next = remaining[(end + 1)..];
                var line = next[start..];
                if (line[end - start] == '\n' || next[0] < '0' || next[0] == '^' || next[width] != ' ' ||
                    !line[..PrefixLength].SequenceEqual(prefix)) break;
                var bytes = Vector256.Create(line.Slice(ScanStart, Vector256<byte>.Count));
                uint stop = SimpleStopMask(bytes);
                if (stop == 0) break;
                int length = ScanStart + System.Numerics.BitOperations.TrailingZeroCount(stop);
                if (line[length] != '\n' || line[length - 1] == '/') break;
                ValidateId(next[..width], format);

                // LF sorts before every simple name byte. If the names
                // match up to the new LF, the new name is equal or shorter.
                uint diff = ~Vector256.Equals(bytes, prior).ExtractMostSignificantBits();
                int first = System.Numerics.BitOperations.TrailingZeroCount(diff) + ScanStart;
                if (first >= length || line[first] <= previous[first]) return false;
                remaining = next;
                previous = line;
                prior = bytes;
                end = start + length;
                count++;
            }
            return true;
        }

        // Two simple names match up to their last eight bytes. Leave remaining
        // at the last matching record so the caller can check for a peeled ID.
        private static bool ConsumeRun(ref ReadOnlySpan<byte> remaining, GitObjectFormat format, int width, int end,
            ReadOnlySpan<byte> previous, ref int count)
        {
            const int tailLength = sizeof(ulong);
            int start = end - tailLength;
            ulong last = BinaryPrimitives.ReadUInt64BigEndian(remaining.Slice(start, tailLength));
            if (last <= BinaryPrimitives.ReadUInt64BigEndian(previous[^tailLength..])) return false;
            int stride = end + 1;
            if (remaining.Length - stride < stride) return true;

            // If IDs repeat, try the whole verified prefix first. Every
            // change still requires a matching separator and a valid ID.
            bool repeated = remaining[width - 1] == remaining[stride + width - 1] &&
                remaining[..width].SequenceEqual(remaining.Slice(stride, width));
            var prefix = remaining[..start];
            while (remaining.Length - stride >= stride)
            {
                var next = remaining[stride..];
                if (next[end] != '\n') break;
                if (!repeated || !next[..start].SequenceEqual(prefix))
                {
                    if (next[0] < '0' || next[0] == '^' ||
                        !next[width..start].SequenceEqual(prefix[width..])) break;
                    ValidateId(next[..width], format);
                    prefix = next[..start];
                }
                var tail = next.Slice(start, tailLength);
                if (!IsSimplePackedSuffix(tail)) break;

                // Big-endian order is byte order for equal-length tails.
                ulong order = BinaryPrimitives.ReadUInt64BigEndian(tail);
                if (order <= last) return false;
                last = order;
                remaining = next;
                count++;
            }
            return true;
        }

        // Compare from the end of the ID through the first LF, inclusive.
        // Differences beyond that LF belong to the following record.
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        private static int MatchingTail(ReadOnlySpan<byte> old, ReadOnlySpan<byte> current)
        {
            if (Vector256.IsHardwareAccelerated && old.Length >= 64 && current.Length >= 64)
            {
                var a = Vector256.Create(old[..32]);
                var b = Vector256.Create(old.Slice(32, 32));
                var lf = Vector256.Create((byte)'\n');
                ulong lines = Vector256.Equals(a, lf).ExtractMostSignificantBits() |
                    ((ulong)Vector256.Equals(b, lf).ExtractMostSignificantBits() << 32);
                if (lines != 0)
                {
                    ulong same = Vector256.Equals(a, Vector256.Create(current[..32])).ExtractMostSignificantBits() |
                        ((ulong)Vector256.Equals(b, Vector256.Create(current.Slice(32, 32))).ExtractMostSignificantBits() << 32);
                    int end = System.Numerics.BitOperations.TrailingZeroCount(lines);
                    return end < System.Numerics.BitOperations.TrailingZeroCount(~same) ? end + 1 : 0;
                }
            }
            int length = old.IndexOf((byte)'\n') + 1;
            return current[..length].SequenceEqual(old[..length]) ? length : 0;
        }

        // Related repositories can have the same names in the same order
        // with different IDs. Only borrow the immutable bytes. Check every
        // ID and compare all other bytes, including separators and newlines.
        private static void ValidateMatchingPrefix(ReadOnlySpan<byte> table, GitObjectFormat format,
            ref int start, ref int count)
        {
            if (table.Length < LargeTableBytes || !Recent.TryGetTarget(out var prior) ||
                prior.Format != format || prior.Start != start || prior.PublishedBytes() is not { } valid ||
                table.Length != valid.Length || !table[..start].SequenceEqual(valid.AsSpan(0, start))) return;

            // Fixed-width runs are cheaper to check directly. Sample the
            // first few line lengths before reading a second table in full.
            int scan = start, changes = 0, lastLength = 0;
            for (int i = 0; i < 10 && scan < valid.Length; i++)
            {
                int length = valid.AsSpan(scan).IndexOf((byte)'\n') + 1;
                if (length != lastLength) changes++;
                scan += length;
                lastLength = length;
            }
            if (changes < 5) return;

            int width = 2 * format.ByteLength();
            int offset = start, previous = start, matched = 0;
            while (offset < table.Length)
            {
                int line = offset;
                bool peel = valid[offset] == '^';
                if (peel)
                {
                    if (table[offset] != '^') break;
                    offset++;
                }
                int length = MatchingTail(valid.AsSpan(offset + width), table[(offset + width)..]);
                if (length == 0 || table[offset] < '0' || table[offset] == '^') break;
                ValidateId(table.Slice(offset, width), format);
                if (!peel)
                {
                    previous = line;
                    matched++;
                }
                offset += width + length;
            }

            // Revisit the last direct record on a mismatch. Its name must
            // sort before the next one, and its peeled ID may have changed.
            start = offset == table.Length ? offset : previous;
            count = offset == table.Length ? matched : Math.Max(0, matched - 1);
        }

        // Validate the table at open, but decode only the requested records.
        // Defer unusual layouts, replacements and names beyond FindRecord's
        // key buffer to the general parser, which also handles unsorted files.
        private static bool ValidateSorted(ReadOnlySpan<byte> table, int start, GitObjectFormat format, out int count)
        {
            count = 0;
            if (!System.Text.Ascii.IsValid(table[..start]) || table[..start].Contains((byte)0)) return false;
            ValidateMatchingPrefix(table, format, ref start, ref count);
            int width = 2 * format.ByteLength();
            const int tailLength = sizeof(ulong);
            bool previousSimple = false;
            ReadOnlySpan<byte> previous = default;
            var remaining = table[start..];
            while (!remaining.IsEmpty)
            {
                // Defer blank lines and comments before parsing a fixed-width ID.
                if (remaining.Length <= width || remaining[0] < '0' || remaining[width] != ' ') return false;
                ValidateId(remaining[..width], format);
                // Try the previous line length. The validated ID, identical
                // prefix (including the namespace) and simple suffix exclude
                // any earlier newline. The suffix cannot add dots or slashes.
                int end = width + 1 + previous.Length;
                ReadOnlySpan<byte> name;
                if (previousSimple && remaining.Length > end && remaining[end] == '\n' &&
                    (previous.Length >= "refs/remotes/"u8.Length + tailLength ||
                     (previous.Length >= "refs/tags/"u8.Length + tailLength && !previous[^tailLength..].Contains((byte)'/'))) &&
                    remaining.Slice(width + 1, previous.Length - tailLength).SequenceEqual(previous[..^tailLength]) &&
                    IsSimplePackedSuffix(remaining.Slice(end - tailLength, tailLength)))
                {
                    if (!ConsumeRun(ref remaining, format, width, end, previous, ref count)) return false;
                    name = remaining[(width + 1)..end];
                }
                else if (TrySimpleLength(remaining[(width + 1)..], out int simpleLength))
                {
                    end = width + 1 + simpleLength;
                    name = remaining[(width + 1)..end];
                    if (name.SequenceCompareTo(previous) <= 0) return false;
                    // Leave equal lengths to the fixed-width run above.
                    if (simpleLength >= PrefixLength && remaining.Length - end - 1 >= width + 1 + ScanBytes &&
                        remaining[2 * end + 1] != '\n')
                    {
                        if (!ConsumeUneven(ref remaining, format, width, ref end, ref count)) return false;
                        name = remaining[(width + 1)..end];
                    }
                    previousSimple = true;
                }
                else
                {
                    // The ID and separator have already been checked.
                    int length = remaining[(width + 1)..].IndexOf((byte)'\n');
                    if (length < 0) return false;
                    end = width + 1 + length;
                    name = remaining[(width + 1)..end].TrimEnd((byte)'\r');
                    if (name.Length > 512 || name.SequenceCompareTo(previous) <= 0) return false;
                    // Skip only the length of the shortest known namespace.
                    int startOfName = "refs/tags/"u8.Length;
                    bool common = IsCommonName(name);
                    if (!common || name[startOfName..].ContainsAnyExcept(SimpleName))
                    {
                        if (name.StartsWith("refs/replace/"u8)) return false;
                        previousSimple = false;
                        if ((!common || !IsValidDottedName(name)) &&
                            RefName.FromStorage(MetadataFile.Decode(name)).IsPrivate) return false;
                    }
                    else
                    {
                        if (name[^1] == '/' || name.IndexOf("//"u8) >= 0) return false;
                        previousSimple = true;
                    }
                }
                previous = name;
                count++;
                remaining = remaining[(end + 1)..];
                if (!remaining.IsEmpty && remaining[0] == '^')
                {
                    end = remaining.IndexOf((byte)'\n');
                    if (end < 1) return false;
                    ValidateId(remaining[1..end].TrimEnd((byte)'\r'), format);
                    remaining = remaining[(end + 1)..];
                }
            }
            return CacheableTable(format, table.Length, count);
        }

        internal Dictionary<string, GitReference> Read(string path, GitObjectFormat format, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var cached = _unread == null ? _last : FirstRead(token, lookup: false);
            var bytes = MetadataFile.ReadSnapshot(path, MaxTableBytes, cached?.Bytes, token);
            if (bytes is null)
            {
                _last = null;
                return [];
            }
            if (cached != null && ReferenceEquals(bytes, cached.Bytes))
            {
                if (cached.References != null) return cached.References;
                var all = cached.Materialize(token);
                _last = new Snapshot(bytes, all, cached.SortedStart, format);
                return all;
            }
            if (cached?.References != null && bytes.Length == cached.Bytes.Length &&
                TryUpdateIds(cached, bytes, format, token) is { } updated)
            {
                _last = new Snapshot(bytes, updated, cached.SortedStart, format);
                return updated;
            }
            return Parse(bytes, format, token);
        }

        private Dictionary<string, GitReference> Parse(byte[] bytes, GitObjectFormat format, CancellationToken token)
        {
            var result = new Dictionary<string, GitReference>(StringComparer.Ordinal);
            int records = SortedStart(bytes);
            string? last = null;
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
                if (records != 0 && last != null && CompareNames(last, name.Value) >= 0) records = 0;
                last = name.Value;
                previous = new GitReference(name.Value, id);
                if (name.IsPrivate || !result.TryAdd(name.Value, previous))
                    throw new InvalidDataException("Private or duplicate packed reference.");
            }
            // Bound both the UTF-8 data and the number of decoded entries.
            _last = CacheableTable(format, bytes.Length, result.Count) ? new Snapshot(bytes, result, records, format) : null;
            return result;
        }

        private static int SortedStart(ReadOnlySpan<byte> bytes)
        {
            int end = bytes.IndexOf((byte)'\n');
            if (end < 0 || !bytes.StartsWith("# pack-refs with:"u8)) return 0;
            var header = bytes[..end].TrimEnd((byte)'\r');
            return header.IndexOf(" sorted "u8) >= 0 || header.EndsWith(" sorted"u8) ? end + 1 : 0;
        }

        // Compare a complete table or a window containing full records. Only
        // accept changes inside existing direct IDs. On a partial read
        // the caller supplies the subset needed for this lookup.
        private static Dictionary<string, GitReference>? TryUpdateIds(Snapshot prior, ReadOnlySpan<byte> bytes,
            GitObjectFormat format, CancellationToken token, int startOffset = 0,
            Dictionary<string, GitReference>? updated = null)
        {
            ReadOnlySpan<byte> old = prior.Bytes.AsSpan(startOffset, bytes.Length);
            int width = 2 * format.ByteLength();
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
                if (prior.GetValueOrDefault(key) is not { } reference) return null;
                // Other operations may still be enumerating the prior dictionary.
                updated ??= new Dictionary<string, GitReference>(prior.References!, StringComparer.Ordinal);
                updated[reference.Name] = reference with { Id = new ObjectId(digest[..count]) };
                offset = space;
            }
            return updated;
        }
    }
}
