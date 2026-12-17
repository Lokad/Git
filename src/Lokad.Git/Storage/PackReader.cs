using System.Buffers;
using Microsoft.Win32.SafeHandles;

namespace Lokad.Git;

// One cursor's view of a pack. Offsets and size are stable for the lifetime
// of the open file, including when a repack unlinks its name.
internal sealed class PackReader : Stream
{
    internal const int SnapshotLimit = 64 * 1024;
    private readonly SafeFileHandle? _file;
    private byte[] _buffer;
    private long _start;
    private int _count;
    private ushort _distantReads;
    private bool _returned;

    internal PackReader(byte[] snapshot) : this(snapshot, 0, snapshot.Length) { }

    internal PackReader(byte[] snapshot, long start, long packLength)
    {
        _buffer = snapshot;
        _start = start;
        _count = snapshot.Length;
        Length = packLength;
    }

    // The caller owns the handle. Reads of nearby entries (including backwards
    // history walks) share a window without relying on FileStream seek behavior.
    internal PackReader(SafeFileHandle file, long length)
    {
        _file = file;
        Length = length;
        _buffer = ArrayPool<byte>.Shared.Rent(16384);
    }

    internal ReadOnlySpan<byte> Peek(int count)
    {
        if (count > _buffer.Length) return default;
        if (Position < _start || Position - _start > _count - count)
            Fill(count);
        return _buffer.AsSpan((int)(Position - _start), count);
    }

    internal bool Matches(long start, ReadOnlySpan<byte> bytes, CancellationToken token)
    {
        Position = start;
        while (!bytes.IsEmpty)
        {
            token.ThrowIfCancellationRequested();
            int n = Math.Min(bytes.Length, _buffer.Length);
            if (!Peek(n).SequenceEqual(bytes[..n])) return false;
            Position += n;
            bytes = bytes[n..];
        }
        return true;
    }

    // Independent reads do not need a window of neighboring objects.
    // Walkers still benefit from reading ahead in both directions.
    internal void PrefetchEntry(long length)
    {
        if (length > 0 && length <= _buffer.Length && Length > _buffer.Length)
            Fill((int)length, exact: true);
    }

    // Interleaved branches can alternate between two distant regions.
    // Both windows borrow the same open handle from the traversal.
    internal PackReader WindowFor(long position, ref PackReader? alternate)
    {
        if (_file is null || Nearby(position)) return this;
        if (alternate is null) return alternate = new PackReader(_file, Length);
        return alternate.Nearby(position) ? alternate : this;
    }

    private bool Nearby(long position) =>
        position >= _start - 4096 && position - _start <= _count + 4096;

    // The ancestry walk knows the full extent of the entry. Fetch the
    // header and compressed bytes in one read when they fit the window.
    internal void SeekCommit(long start, long end)
    {
        Position = start;
        if (_file != null && end > start && end - start <= _buffer.Length &&
            (start < _start || end - _start > _count))
            Fill((int)(end - start), ancestry: true);
    }

    private void Fill(int count, bool exact = false, bool ancestry = false)
    {
        if (_file is null || Position < 0 || count > Length - Position)
            throw new EndOfStreamException();
        // Header and trailer checks always precede a seek. Avoid pulling
        // in a full window at either edge just to validate the pack.
        exact |= Length > _buffer.Length && (Position == 0 || count == Length - Position);
        int room = _buffer.Length - count;
        int behind = room / 2;
        if (ancestry)
        {
            if (Nearby(Position))
            {
                // Bias the window towards the next likely parent.
                _distantReads = 0;
                behind = Position < _start ? room - room / 8 : room / 8;
            }
            else if (Length <= 4 * 1024 * 1024 && ++_distantReads == 32 + Length / 32768)
            {
                // Scattered commits can cost one system call apiece. For a
                // small pack, read the whole file into this cursor's window
                // after 32 distant refills plus one per 32 KiB of pack.
                var all = ArrayPool<byte>.Shared.Rent((int)Length);
                ArrayPool<byte>.Shared.Return(_buffer);
                _buffer = all;
                behind = (int)Position;
            }
            else exact = true;
        }
        _start = exact ? Position : Math.Max(0, Position - behind);
        int size = exact ? count : (int)Math.Min(Length - _start, _buffer.Length);
        _count = 0;
        ReadAt(_file, _buffer.AsSpan(0, size), _start);
        _count = size;
    }

    internal static void ReadAt(SafeFileHandle file, Span<byte> bytes, long offset)
    {
        while (!bytes.IsEmpty)
        {
            int read = RandomAccess.Read(file, bytes, offset);
            if (read == 0) throw new EndOfStreamException();
            bytes = bytes[read..];
            offset += read;
        }
    }

    public override int ReadByte()
    {
        if (Position >= Length) return -1;
        int value = Peek(1)[0];
        Position++;
        return value;
    }

    public override int Read(Span<byte> buffer)
    {
        if (Position >= Length) return 0;
        int count = (int)Math.Min(Length - Position, Math.Min(_buffer.Length, buffer.Length));
        Peek(count).CopyTo(buffer);
        Position += count;
        return count;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_returned && _file is not null)
        {
            ArrayPool<byte>.Shared.Return(_buffer);
            _returned = true;
        }
        base.Dispose(disposing);
    }

    public override long Length { get; }
    public override long Position { get; set; }
    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override bool CanRead => true;
    public override bool CanWrite => false;
    public override bool CanSeek => true;
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => checked(Position + offset),
        SeekOrigin.End => checked(Length + offset),
        _ => throw new ArgumentOutOfRangeException(nameof(origin))
    };
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
