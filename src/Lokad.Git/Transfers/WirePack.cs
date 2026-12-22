using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Lokad.Git;

// A wire pack has no index. Validate its trailer before inflation, then
// resolve delta dependencies by offset or ID. Keep payloads and programs
// in a single scratch file. Only independently verified objects are exported.
internal sealed class WirePack(Repository repo, IncomingPack output, CancellationToken token,
    long budget = 16L << 30) : IDisposable
{
    private readonly FileStream _scratch = Scratch.CreateFile();
    private readonly record struct Payload(long Start, long Length, GitObjectKind Kind, int Depth);
    private readonly record struct Delta(long Offset, Payload Program);
    private readonly Dictionary<ObjectId, List<Delta>> _byId = new(ObjectId.DigestComparer.Instance);
    private readonly Dictionary<long, List<Delta>> _byOffset = [];
    private readonly Queue<(long Offset, ObjectId Id, Payload Data)> _ready = [];
    private readonly Dictionary<ObjectId, (long Offset, Payload Data)> _emitted = new(ObjectId.DigestComparer.Instance);

    public void Dispose() => _scratch.Dispose();

    // The bytes in each slice were hashed as they were expanded. Keep them
    // private to the connectivity walk and avoid expanding entire chains again.
    internal GitObject? Find(ObjectId id) => _emitted.TryGetValue(id, out var item)
        ? new GitObject(id, item.Data.Kind, Open(item.Data)) : null;

    internal void Ingest(Stream input)
    {
        token.ThrowIfCancellationRequested();
        try { Decode(input); }
        catch (EndOfStreamException e) { throw new InvalidDataException("Truncated transfer pack.", e); }
    }

    private void Decode(Stream input)
    {
        int size = repo.Format.ByteLength();
        long end = input.Length - size;
        if (end < 12) throw new InvalidDataException("Truncated pack header.");
        input.Position = 0;
        using var hash = IncrementalHash.CreateHash(repo.Format.HashAlgorithm());
        byte[] buffer = new byte[65536];
        while (input.Position < end)
        {
            token.ThrowIfCancellationRequested();
            int bytes = (int)Math.Min(end - input.Position, buffer.Length);
            input.ReadExactly(buffer.AsSpan(0, bytes));
            hash.AppendData(buffer, 0, bytes);
        }
        Span<byte> digest = stackalloc byte[size];
        input.ReadExactly(digest);
        byte[] checksum = hash.GetHashAndReset();
        if (!digest.SequenceEqual(checksum)) throw new InvalidDataException("Wire pack checksum mismatch.");

        input.Position = 0;
        Span<byte> header = stackalloc byte[12];
        input.ReadExactly(header);
        if (!header.StartsWith("PACK"u8) || BinaryPrimitives.ReadInt32BigEndian(header[4..]) is not (2 or 3))
            throw new InvalidDataException("Unsupported wire pack header.");
        uint count = BinaryPrimitives.ReadUInt32BigEndian(header[8..]);
        if (count > 1_000_000) throw new NotSupportedException("More than one million objects in a transfer pack.");
        if (count > (end - 12) / 9) throw new InvalidDataException("Invalid wire pack size.");
        for (int i = 0; i < count; i++)
        {
            token.ThrowIfCancellationRequested();
            long offset = input.Position;
            int first = input.ReadByte();
            if (offset >= end || first < 0) throw new InvalidDataException("Missing pack entry.");
            long length = PackStore.ReadLength(input, first);
            int type = (first >> 4) & 7;
            List<Delta>? wait = null;
            if (type == 6)
            {
                long distance = PackStore.ReadDistance(input);
                if (distance == 0 || distance > offset - 12) throw new InvalidDataException("Invalid delta distance.");
                long basis = offset - distance;
                if (!_byOffset.TryGetValue(basis, out wait)) _byOffset.Add(basis, wait = []);
            }
            else if (type == 7)
            {
                input.ReadExactly(digest);
                var basis = new ObjectId(digest);
                if (!_byId.TryGetValue(basis, out wait)) _byId.Add(basis, wait = []);
            }
            else if (type is not (>= 1 and <= 4)) throw new InvalidDataException("Unknown wire pack entry type.");

            var (id, data) = Inflate(input, end, length, (GitObjectKind)type, buffer);
            if (wait == null) _ready.Enqueue((offset, id, data));
            else wait.Add(new Delta(offset, data));
        }
        if (input.Position != end) throw new InvalidDataException("Invalid wire pack entry extent.");

        Resolve();
        bool thin = _byId.Count != 0;
        // Thin packs omit bases the receiver advertised. A referenced base
        // may also be the result of a delta that appears later in the pack.
        foreach (var id in _byId.Keys.ToArray())
        {
            token.ThrowIfCancellationRequested();
            if (!_byId.ContainsKey(id)) continue;
            GitObject basis;
            try { basis = repo.ReadObject(id, token); }
            catch (GitObjectNotFoundException) { continue; }
            using (basis)
            {
                var (_, payload) = Append(basis.Content, basis.Length, basis.Kind, 0);
                Expand(payload, _byId[id]);
                _byId.Remove(id);
            }
            Resolve();
        }
        if (_byId.Count != 0 || _byOffset.Count != 0 || _emitted.Count != count)
            throw new InvalidDataException("Missing or cyclic wire pack delta base.");

        if (!thin)
        {
            // Each base is in this pack. Preserve its offsets and compressed
            // programs instead of writing a second copy as whole objects.
            output.Import(input, header[7], checksum, _emitted.Select(e => (e.Key, e.Value.Offset)), token);
            return;
        }
        // A thin pack cannot stand alone. Store only received objects.
        foreach (var (id, entry) in _emitted)
        {
            token.ThrowIfCancellationRequested();
            using var stream = Open(entry.Data);
            using var obj = GitObject.ReadVerified(id, entry.Data.Kind, entry.Data.Length, stream, token);
            output.Add(obj, token);
        }
    }

    private (ObjectId, Payload) Inflate(Stream input, long end, long length, GitObjectKind kind, byte[] buffer)
    {
#if NET10_0
        long start = input.Position;
        using var member = new MemberInput(input, end);
        using var inflated = new ZLibStream(member, CompressionMode.Decompress, leaveOpen: true);
        var result = Append(inflated, length, kind, 0);
        // .NET 10 consumes the entire last read. A valid trailer ends in
        // that read, possibly straddling its left edge. Locate its Adler-32.
        uint adler = 1;
        using (var payload = Open(result.Item2))
        {
            int n;
            while ((n = payload.Read(buffer)) > 0)
            {
                token.ThrowIfCancellationRequested();
                adler = SmallInflater.Adler32(buffer.AsSpan(0, n), adler);
            }
        }
        long left = Math.Max(start, member.LastRead - 3);
        var tail = buffer.AsSpan(0, (int)(input.Position - left));
        input.Position = left;
        input.ReadExactly(tail);
        Span<byte> checksum = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(checksum, adler);
        int match = tail.IndexOf(checksum);
        if (match < 0) throw new InvalidDataException("Missing pack member checksum.");
        if (tail[(match + 1)..].IndexOf(checksum) < 0) input.Position = left + match + 4;
        else
        {
            // Repeated trailers or coincidental matches need an exact
            // boundary. Feed one byte at a time only on this ambiguous path.
            input.Position = start;
            using var exact = new MemberInput(input, end, 1);
            using var retry = new ZLibStream(exact, CompressionMode.Decompress);
            while (retry.Read(buffer) > 0) token.ThrowIfCancellationRequested();
        }
        return result;
#else
        // .NET 11 rewinds unread bytes when the underlying stream is seekable.
        using var inflated = new ZLibStream(input, CompressionMode.Decompress, leaveOpen: true);
        return Append(inflated, length, kind, 0);
#endif
    }

#if NET10_0
    private sealed class MemberInput(Stream input, long end, int limit = 8192) : ReadOnlyStream
    {
        internal long LastRead { get; private set; }
        public override int Read(Span<byte> buffer)
        {
            LastRead = input.Position;
            int count = (int)Math.Min(end - LastRead, Math.Min(limit, buffer.Length));
            if (count <= 0) throw new InvalidDataException("Truncated wire pack member.");
            int n = input.Read(buffer[..count]);
            return n > 0 ? n : throw new EndOfStreamException();
        }
    }
#endif

    private (ObjectId, Payload) Append(Stream stream, long length, GitObjectKind kind, int depth)
    {
        if (length < 0 || length > budget - _scratch.Length)
            throw new NotSupportedException("Expanded transfer exceeds its scratch space limit.");
        if (kind is GitObjectKind.Commit or GitObjectKind.Tree or GitObjectKind.Tag && length > 64L << 20)
            throw new NotSupportedException("Transfer metadata exceeds 64 MiB.");
        long start = _scratch.Position = _scratch.Length;
        using var hash = IncrementalHash.CreateHash(repo.Format.HashAlgorithm());
        if (kind is >= GitObjectKind.Commit and <= GitObjectKind.Tag)
        {
            Span<byte> header = stackalloc byte[32];
            hash.AppendData(header[..GitObject.WriteHeader(header, kind, length)]);
        }
        GitObject.CopyAndHash(stream, _scratch, length, hash, token);
        return (new ObjectId(hash.GetHashAndReset()), new(start, length, kind, depth));
    }

    private void Resolve()
    {
        while (_ready.TryDequeue(out var item))
        {
            token.ThrowIfCancellationRequested();
            if (!_emitted.TryAdd(item.Id, (item.Offset, item.Data)))
                throw new InvalidDataException("Duplicate wire pack object.");
            if (_byOffset.Remove(item.Offset, out var offsets)) Expand(item.Data, offsets);
            if (_byId.Remove(item.Id, out var ids)) Expand(item.Data, ids);
        }
    }

    private void Expand(Payload basis, List<Delta> dependents)
    {
        if (basis.Depth >= 4095) throw new NotSupportedException("Wire pack delta chain exceeds 4,096 entries.");
        foreach (var dependent in dependents)
        {
            token.ThrowIfCancellationRequested();
            using var bytes = Open(basis);
            using var instructions = new BufferedStream(Open(dependent.Program));
            using var delta = new PackDeltaStream(bytes, instructions, instructions.Length, token);
            var (id, data) = Append(delta, delta.Length, basis.Kind, basis.Depth + 1);
            _ready.Enqueue((dependent.Offset, id, data));
        }
    }

    private Slice Open(Payload data)
    {
        _scratch.Flush();
        return new Slice(_scratch, data.Start, data.Length);
    }

    private sealed class Slice(FileStream file, long start, long length) : ReadOnlyStream
    {
        public override long Length => length;
        public override long Position { get; set; }
        public override int Read(Span<byte> buffer)
        {
            if (Position < 0 || Position > length) throw new InvalidDataException("Invalid transfer object offset.");
            int count = (int)Math.Min(buffer.Length, length - Position);
            if (count == 0) return 0;
            int n = RandomAccess.Read(file.SafeFileHandle, buffer[..count], start + Position);
            Position += n;
            return n;
        }
        public override bool CanSeek => true;
    }
}
