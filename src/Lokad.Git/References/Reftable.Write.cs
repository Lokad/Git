using System.IO.Compression;
using System.Text;
using static System.Buffers.Binary.BinaryPrimitives;

namespace Lokad.Git;

internal sealed partial class Reftable
{
    internal sealed class Batch
    {
        internal readonly Dictionary<string, GitReference?> Refs = new(StringComparer.Ordinal);
        internal readonly Dictionary<LogKey, Log?> Logs = [];
        internal bool Empty => Refs.Count == 0 && Logs.Count == 0;
    }

    private static readonly UTF8Encoding Utf8 = new(false, true);

    internal static Log Entry(ObjectId? old, ObjectId? next, GitIdentity actor, string message)
    {
        using var detail = new MemoryStream();
        WriteString(detail, actor.Name);
        WriteString(detail, actor.Email);
        WriteNumber(detail, (ulong)actor.When.ToUnixTimeSeconds());
        Span<byte> offset = stackalloc byte[2];
        WriteInt16BigEndian(offset, (short)actor.When.Offset.TotalMinutes);
        detail.Write(offset);
        WriteString(detail, message + "\n");
        return new(old, next, detail.ToArray());
    }

    // One ref block and one optional log block need no secondary indexes.
    // Append small batches and fold an entire stack periodically under its lock.
    internal void Write(Stream output, Batch batch, bool compact, CancellationToken token)
    {
        ulong next = checked(Max + 1);
        ulong min = compact && Max != 0 ? Min : next;
        int header = format == GitObjectFormat.Sha1 ? 24 : 28;
        var refs = new Block(header);
        var logs = new Block(0);
        var comparer = Comparer<string>.Create(RefStore.CompareNames);
        if (compact)
        {
            foreach (var (name, value) in batch.Refs)
            {
                if (value == null) Refs.Remove(name);
                else Refs[name] = value;
                Indexes[name] = next;
            }
            foreach (var (key, value) in batch.Logs)
            {
                if (value == null) Logs.Remove(key);
                else Logs[key] = value.Value;
            }
            foreach (var (name, value) in Refs.OrderBy(pair => pair.Key, comparer))
                WriteRef(name, value, Indexes[name]);
        }
        else
            foreach (var (name, value) in batch.Refs.OrderBy(pair => pair.Key, comparer))
                WriteRef(name, value, next);
        if (refs.Empty) logs = new Block(header);
        if (compact)
        {
            foreach (var (key, value) in Logs.OrderBy(pair => pair.Key.Name, comparer).ThenByDescending(pair => pair.Key.Index))
                WriteLog(key, value);
        }
        else
            foreach (var (key, value) in batch.Logs.OrderBy(pair => pair.Key.Name, comparer).ThenByDescending(pair => pair.Key.Index))
                WriteLog(key, value);

        int refLength = refs.Finish(), logLength = logs.Finish();
        Span<byte> footer = stackalloc byte[header + 44];
        footer.Clear();
        "REFT"u8.CopyTo(footer);
        footer[4] = header == 24 ? (byte)1 : (byte)2;
        Put24(footer[5..], Math.Max(4096, Math.Max(refLength, logLength)));
        WriteUInt64BigEndian(footer[8..], min);
        WriteUInt64BigEndian(footer[16..], next);
        if (header == 28) "s256"u8.CopyTo(footer[24..]);
        if (!logs.Empty) WriteUInt64BigEndian(footer[(header + 24)..], (ulong)refLength);
        WriteUInt32BigEndian(footer[^4..], Crc32.Append(0, footer[..^4]));
        output.Write(footer[..header]);
        refs.Emit(output, 'r', refLength);
        logs.Emit(output, 'g', logLength);
        output.Write(footer);

        void WriteRef(string name, GitReference? value, ulong index)
        {
            token.ThrowIfCancellationRequested();
            int type = value == null ? 0 : value.SymbolicTarget != null ? 3 : value.PeeledId.HasValue ? 2 : 1;
            refs.Key(Utf8.GetBytes(name), type);
            WriteNumber(refs.Data, index - min);
            if (value == null) return;
            if (value.SymbolicTarget != null) WriteString(refs.Data, value.SymbolicTarget);
            else
            {
                WriteId(refs.Data, value.Id);
                if (value.PeeledId.HasValue) WriteId(refs.Data, value.PeeledId);
            }
        }

        void WriteLog(LogKey key, Log? value)
        {
            token.ThrowIfCancellationRequested();
            var bytes = new byte[Utf8.GetByteCount(key.Name) + 9];
            Utf8.GetBytes(key.Name, bytes);
            WriteUInt64BigEndian(bytes.AsSpan(^8), ~key.Index);
            logs.Key(bytes, value.HasValue ? 1 : 0);
            if (value is not { } entry) return;
            WriteId(logs.Data, entry.Old);
            WriteId(logs.Data, entry.New);
            logs.Data.Write(entry.Detail);
        }
    }

    private void WriteId(Stream stream, ObjectId? id)
    {
        Span<byte> bytes = stackalloc byte[format.ByteLength()];
        if (id.HasValue) id.Value.CopyTo(bytes);
        else bytes.Clear();
        stream.Write(bytes);
    }

    private sealed class Block(int header)
    {
        internal readonly MemoryStream Data = new();
        private readonly List<int> _restarts = [];
        private int _records;
        private byte[] _previous = [];
        internal bool Empty => _records == 0;

        internal void Key(byte[] key, int type)
        {
            int prefix = 0;
            if (_records++ % 16 == 0)
                _restarts.Add(header + 4 + (int)Data.Length);
            else prefix = key.AsSpan().CommonPrefixLength(_previous);
            if (Data.Length > 0xffffff || _restarts.Count > ushort.MaxValue) throw TooLarge();
            WriteNumber(Data, (ulong)prefix);
            WriteNumber(Data, (ulong)(((key.Length - prefix) << 3) | type));
            Data.Write(key.AsSpan(prefix));
            _previous = key;
        }

        internal int Finish()
        {
            if (Empty) return 0;
            Span<byte> tmp = stackalloc byte[3];
            foreach (int offset in _restarts)
            {
                Put24(tmp, offset);
                Data.Write(tmp);
            }
            WriteUInt16BigEndian(tmp, (ushort)_restarts.Count);
            Data.Write(tmp[..2]);
            int length = header + 4 + (int)Data.Length;
            return length <= 0xffffff ? length : throw TooLarge();
        }

        internal void Emit(Stream output, char kind, int size)
        {
            if (Empty) return;
            Span<byte> prefix = stackalloc byte[4];
            prefix[0] = (byte)kind;
            Put24(prefix[1..], size);
            output.Write(prefix);
            if (kind == 'r') Data.WriteTo(output);
            else
            {
                using var z = new ZLibStream(output, CompressionLevel.Fastest, leaveOpen: true);
                Data.WriteTo(z);
            }
        }

        private static NotSupportedException TooLarge() =>
            new("Reftable writes require each encoded block to fit in 16 MiB.");
    }

    private static void Put24(Span<byte> destination, int value)
    {
        destination[0] = (byte)(value >> 16);
        destination[1] = (byte)(value >> 8);
        destination[2] = (byte)value;
    }

    private static void WriteString(Stream output, string text)
    {
        byte[] bytes = Utf8.GetBytes(text);
        WriteNumber(output, (ulong)bytes.Length);
        output.Write(bytes);
    }

    private static void WriteNumber(Stream output, ulong value)
    {
        Span<byte> bytes = stackalloc byte[10];
        int start = bytes.Length;
        bytes[--start] = (byte)(value & 127);
        while ((value >>= 7) != 0) bytes[--start] = (byte)(128 | (--value & 127));
        output.Write(bytes[start..]);
    }
}
