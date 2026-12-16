namespace Lokad.NGit;

/// <summary>Require one complete zlib stream within an exact byte range. The caller owns the input.</summary>
internal sealed class ZlibSource(Stream input, long length) : Stream
{
    private long _remaining = length;

    public override int Read(Span<byte> buffer)
    {
        if (buffer.IsEmpty) return 0;
        // ZLibStream can accept a short checksum if its input reports EOF. It can also
        // read ahead, so deliver the very last byte separately to expose trailing data.
        if (_remaining <= 0) throw new InvalidDataException("Incomplete zlib stream.");
        int count = (int)Math.Min(buffer.Length, _remaining > 1 ? _remaining - 1 : 1);
        int read = input.Read(buffer[..count]);
        if (read == 0) throw new InvalidDataException("Truncated compressed data.");
        _remaining -= read;
        return read;
    }

    internal void EnsureConsumed()
    {
        if (_remaining != 0) throw new InvalidDataException("Trailing data after zlib stream.");
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
    public override bool CanRead => true;
    public override bool CanWrite => false;
    public override bool CanSeek => false;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
    public override void Flush() { }
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
