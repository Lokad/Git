using System.Security.Cryptography;

namespace Lokad.Git;

public sealed partial class Repository
{
    // One immutable result per handle. Keep verified tips, their root
    // trees and a bounded sample of subtrees, never the entire graph.
    private volatile FetchProof? _verifiedPoll;

    private FetchProof? BeginFetchProof(Repository? source, FetchSelection selection,
        IReadOnlySet<ObjectId> boundaries, CancellationToken token)
    {
        if (_layout.FullVerification || boundaries.Count != 0 || !selection.CanReuseConnectivity) return null;
        return FetchProof.Begin(this, source, selection, _verifiedPoll, token);
    }

    internal sealed class FetchProof
    {
        private readonly Dictionary<string, byte[]> _receiver;
        private readonly Dictionary<string, byte[]>? _source;
        private const int SubtreeLimit = 4096;
        private readonly HashSet<ObjectId> _subtrees = new(ObjectId.DigestComparer.Instance);
        private HashSet<ObjectId>? _previousSubtrees;
        private readonly HashSet<FetchSelection.AutoTag> _unreachable = [];
        internal bool Retain { get; private set; }
        internal readonly Dictionary<ObjectId, ObjectId> TipTrees = new(ObjectId.DigestComparer.Instance);
        internal Dictionary<ObjectId, GitObjectKind> Known { get; private set; } = new(ObjectId.DigestComparer.Instance);

        private FetchProof(Dictionary<string, byte[]> receiver, Dictionary<string, byte[]>? source)
        {
            _receiver = receiver;
            _source = source;
        }

        internal static FetchProof? Begin(Repository repo, Repository? source, FetchSelection selection,
            FetchProof? previous, CancellationToken token)
        {
            var receiver = Capture(repo, token);
            if (receiver == null) return null;
            var remote = source == null ? null : Capture(source, token);
            if (source != null && remote == null) return null;
            var proof = new FetchProof(receiver, remote);
            foreach (var id in selection.Wants.Values) proof.TipTrees[id] = default;
            if (previous == null || !Matches(previous._receiver, receiver) ||
                source != null && (previous._source == null || !Matches(previous._source, remote, source, token)))
                return proof;

            // Presence in an old walk does not prove reachability from today's
            // roots. Reuse a negative answer only for the same graph and tag.
            if (previous._unreachable.Count != 0 && previous.TipTrees.Count == proof.TipTrees.Count &&
                previous.TipTrees.Keys.All(proof.TipTrees.ContainsKey) && remote?.Count == previous._source?.Count)
            {
                foreach (var tag in selection.PendingTags)
                    if (previous._unreachable.Contains(tag)) proof._unreachable.Add(tag);
                selection.PendingTags.RemoveAll(proof._unreachable.Contains);
            }
            if (selection.PendingTags.Any(tag => !proof.TipTrees.ContainsKey(tag.Target))) return proof;

            proof._previousSubtrees = previous._subtrees;
            foreach (var (id, tree) in previous.TipTrees)
            {
                var kind = previous.Known[id];
                proof.Known[id] = kind;
                if (kind == GitObjectKind.Commit) proof.Known[tree] = GitObjectKind.Tree;
                if (proof.TipTrees.ContainsKey(id)) proof.TipTrees[id] = tree;
            }
            return proof;
        }

        // A verified directory covers its descendants. Prefer the directory
        // IDs referenced by newly opened trees over historical entries.
        internal void VisitSubtree(ObjectId id)
        {
            if (_previousSubtrees?.Contains(id) == true) Known.TryAdd(id, GitObjectKind.Tree);
            if (_subtrees.Count < SubtreeLimit) _subtrees.Add(id);
        }

        internal void Complete(Repository repo, Repository? source, IncomingPack pack,
            FetchSelection selection, CancellationToken token)
        {
            // Bind the new proof to the verified quarantine bytes, before
            // moving them into storage. The receiver is rechecked under lock.
            if (pack.PreparedBase is { } path)
            {
                string index = Path.Combine(repo.CommonDirectory, "objects", "pack", Path.GetFileName(path) + ".idx");
                _receiver[index] = Digest(path + ".idx", token);
            }
            if (_previousSubtrees != null)
            {
                foreach (var id in _previousSubtrees)
                {
                    if (_subtrees.Count == SubtreeLimit) break;
                    _subtrees.Add(id);
                }
                _previousSubtrees = null;
            }
            foreach (var tag in selection.PendingTags)
                if (!selection.Wants.ContainsKey(tag.Name)) _unreachable.Add(tag);
            Known = selection.Wants.Values.Distinct().ToDictionary(id => id, id => Known[id], ObjectId.DigestComparer.Instance);
            Retain = source == null || Matches(_source!, Capture(source, token));
        }

        internal Dictionary<ObjectId, GitObjectKind>? Confirm(Repository repo, CancellationToken token)
        {
            if (Matches(_receiver, Capture(repo, token))) return Known;
            Retain = false;
            return null;
        }

        private static bool Matches(Dictionary<string, byte[]> expected, Dictionary<string, byte[]>? actual,
            Repository? source = null, CancellationToken token = default)
        {
            if (actual == null || expected.Count > actual.Count) return false;
            foreach (var (path, digest) in expected)
                if (!digest.AsSpan().SequenceEqual(actual.GetValueOrDefault(path))) return false;
            if (expected.Count == actual.Count) return true;
            if (source == null) return false;
            // A local mirror can gain incremental packs between polls. Check
            // every entry of an addition, including copies of known objects.
            try
            {
                foreach (var path in actual.Keys)
                    if (!expected.ContainsKey(path)) source._packs.VerifyPack(path, token);
                return true;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return false;
            }
        }

        private static Dictionary<string, byte[]>? Capture(Repository repo, CancellationToken token)
        {
            try
            {
                string objects = Path.Combine(repo.CommonDirectory, "objects");
                foreach (var dir in Directory.EnumerateDirectories(objects, "??"))
                    if (Directory.EnumerateFileSystemEntries(dir).Any()) return null;
                var packs = new Dictionary<string, byte[]>(StringComparer.Ordinal);
                foreach (string index in Directory.EnumerateFiles(Path.Combine(objects, "pack"), "pack-*.idx"))
                {
                    token.ThrowIfCancellationRequested();
                    if (new FileInfo(index).LinkTarget != null ||
                        new FileInfo(Path.ChangeExtension(index, ".pack")).LinkTarget != null) return null;
                    packs.Add(index, Digest(index, token));
                }
                return packs;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // A concurrent repack or unreadable file requires an ordinary walk.
                return null;
            }
        }

        private static byte[] Digest(string index, CancellationToken token)
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            Append(index);
            Append(Path.ChangeExtension(index, ".pack"));
            return hash.GetHashAndReset();

            void Append(string path)
            {
                using var file = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
                long length = file.Length;
                hash.AppendData(BitConverter.GetBytes(length));
                GitObject.CopyAndHash(file, Stream.Null, length, hash, token);
            }
        }
    }
}
