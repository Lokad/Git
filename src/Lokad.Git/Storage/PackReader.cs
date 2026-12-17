using System.Buffers;
using Microsoft.Win32.SafeHandles;

namespace Lokad.Git;

// One cursor's view of a pack. Offsets and size are stable for the lifetime
// of the open file, including when a repack unlinks its name.
internal sealed class PackReader : Stream
{
    internal const int SnapshotLimit = 64 * 1024;
    private readonly SafeFileHandle? _file;
    private readonly byte[] _buffer;
    private long _start;
    private int _count;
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

    private void Fill(int count)
    {
        if (_file is null || Position < 0 || count > Length - Position)
            throw new EndOfStreamException();
        // Header and trailer checks always precede a seek. Avoid pulling
        // in a full window at either edge just to validate the pack.
        bool edge = Position == 0 || count == Length - Position;
        _start = edge ? Position : Math.Max(0, Position - (_buffer.Length - count) / 2);
        int size = edge ? count : (int)Math.Min(Length - _start, _buffer.Length);
        _count = 0;
        while (_count < size)
        {
            int read = RandomAccess.Read(_file, _buffer.AsSpan(_count, size - _count), _start + _count);
            if (read == 0) throw new EndOfStreamException();
            _count += read;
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
