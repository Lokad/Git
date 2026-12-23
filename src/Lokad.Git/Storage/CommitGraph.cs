using System.Buffers.Binary;
using System.Collections;
using System.Security.Cryptography;

namespace Lokad.Git;

// A single query's reachability bitmap over Git's sorted object names.
// Split graphs, missing tips and invalid accelerators fall back to objects.
internal sealed class CommitGraph
{
    private readonly ReadOnlyMemory<byte> _names;
    private readonly int _width;
    private readonly BitArray _reachable;

    private CommitGraph(ReadOnlyMemory<byte> names, int width)
    {
        _names = names;
        _width = width;
        _reachable = new BitArray(names.Length / width);
    }

    internal bool Contains(ObjectId id)
    {
        int position = Find(id);
        return position >= 0 && _reachable[position];
    }

    private int Find(ObjectId id)
    {
        int low = 0, high = _reachable.Length;
        while (low < high)
        {
            int mid = (low + high) / 2;
            var candidate = new ObjectId(_names.Span.Slice(mid * _width, _width));
            int order = candidate.CompareDigest(id);
            if (order < 0) low = mid + 1;
            else if (order > 0) high = mid;
            else return candidate == id ? mid : -1;
        }
        return -1;
    }

    internal static CommitGraph? Ancestors(string directory, ObjectId tip, CancellationToken token)
    {
        string path = Path.Combine(directory, "objects", "info", "commit-graph");
        byte[]? data;
        try
        {
            if (!File.Exists(path) || new FileInfo(path).LinkTarget != null) return null;
            data = MetadataFile.ReadSnapshot(path, 64 << 20, null, token);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException) { return null; }

        int width = tip.Format.ByteLength();
        if (data == null || data.Length < 20 + width || !data.AsSpan(0, 5).SequenceEqual("CGPH\x01"u8) ||
            data[5] != (width == 20 ? 1 : 2) || data[7] != 0) return null;
        var body = data.AsSpan(..^width);
        int chunks = data[6];
        int start = 8 + 12 * (chunks + 1);
        if (body.Length < start || !CryptographicOperations.HashData(tip.Format.HashAlgorithm(), body)
            .AsSpan().SequenceEqual(data.AsSpan(^width))) return null;

        ReadOnlyMemory<byte> names = default;
        ReadOnlySpan<byte> commits = default, edges = default;
        int count = -1;
        for (int i = 0; i < chunks; i++)
        {
            var row = body[(8 + i * 12)..];
            long end = BinaryPrimitives.ReadInt64BigEndian(row[16..]);
            if (BinaryPrimitives.ReadInt64BigEndian(row[4..]) != start || end < start || end > body.Length)
                return null;
            var chunk = data.AsMemory(start, (int)end - start);
            if (row[..4].SequenceEqual("OIDF"u8) && chunk.Length == 1024)
                count = BinaryPrimitives.ReadInt32BigEndian(chunk.Span[^4..]);
            else if (row[..4].SequenceEqual("OIDL"u8)) names = chunk;
            else if (row[..4].SequenceEqual("CDAT"u8)) commits = chunk.Span;
            else if (row[..4].SequenceEqual("EDGE"u8)) edges = chunk.Span;
            start = (int)end;
        }
        if (start != body.Length || BinaryPrimitives.ReadUInt32BigEndian(body[(8 + chunks * 12)..]) != 0 ||
            count <= 0 || names.Length != (long)count * width ||
            commits.Length != (long)count * (width + 16) || edges.Length % 4 != 0) return null;

        for (int i = 1; i < count; i++)
        {
            if ((i & 4095) == 0) token.ThrowIfCancellationRequested();
            if (names.Span.Slice((i - 1) * width, width).SequenceCompareTo(names.Span.Slice(i * width, width)) >= 0)
                return null;
        }

        var graph = new CommitGraph(names, width);
        return graph.Walk(tip, commits, edges, token) ? graph : null;
    }

    private bool Walk(ObjectId tip, ReadOnlySpan<byte> commits, ReadOnlySpan<byte> edges, CancellationToken token)
    {
        const int noParent = 0x70000000;
        var pending = new Stack<int>();
        if (!Push(Find(tip))) return false;
        int remaining = edges.Length / 4;
        while (pending.TryPop(out int position))
        {
            token.ThrowIfCancellationRequested();
            var parents = commits[(position * (_width + 16) + _width)..];
            int first = BinaryPrimitives.ReadInt32BigEndian(parents);
            int second = BinaryPrimitives.ReadInt32BigEndian(parents[4..]);
            if (first == noParent)
            {
                if (second != noParent) return false;
                continue;
            }
            if (!Push(first)) return false;
            if (second == noParent) continue;
            if (second >= 0)
            {
                if (!Push(second)) return false;
                continue;
            }

            // An octopus merge stores the remaining parents in EDGE. The
            // high bit on the final parent terminates this particular list.
            int index = second & int.MaxValue;
            int edge;
            do
            {
                token.ThrowIfCancellationRequested();
                if (index >= edges.Length / 4 || remaining-- == 0) return false;
                edge = BinaryPrimitives.ReadInt32BigEndian(edges[(index++ * 4)..]);
                if (!Push(edge & int.MaxValue)) return false;
            } while (edge >= 0);
        }
        return true;

        bool Push(int index)
        {
            if ((uint)index >= (uint)_reachable.Length) return false;
            if (!_reachable[index])
            {
                _reachable[index] = true;
                pending.Push(index);
            }
            return true;
        }
    }
}
