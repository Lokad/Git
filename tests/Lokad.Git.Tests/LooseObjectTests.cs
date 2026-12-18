using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Lokad.Git.Tests;

public sealed class LooseObjectTests : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    public void Dispose() => _root.Delete(recursive: true);

    [Theory]
    [InlineData(20)]
    [InlineData(32)]
    public void CompleteIdsAreValues(int size)
    {
        byte[] raw = Enumerable.Range(1, size).Select(i => (byte)i).ToArray();
        var id = new ObjectId(raw);
        string hex = Convert.ToHexString(raw);
        Assert.Equal(id, ObjectId.Parse(hex));
        Assert.Equal(hex.ToLowerInvariant(), id.ToString());
        raw[^1] = 0;
        Assert.NotEqual(id, new ObjectId(raw));
        id.CopyTo(raw);
        Assert.Equal(hex, Convert.ToHexString(raw));
        Assert.False(ObjectId.TryParse(hex.AsSpan()[..^1], out _));
        Assert.False(ObjectId.TryParse("g" + hex[1..], out _));
        Assert.NotEqual(new ObjectId(new byte[20]), new ObjectId(new byte[32]));
    }

    [Theory]
    [InlineData(GitObjectFormat.Sha1)]
    [InlineData(GitObjectFormat.Sha256)]
    public void HeaderIdsRequireAFullNonzeroHexDigest(GitObjectFormat format)
    {
        void Reject(byte[] data)
        {
            Assert.Throws<InvalidDataException>(() => ObjectId.ValidateHeader(data, format));
            Assert.Throws<InvalidDataException>(() => ObjectId.FromHeader(data, format));
        }

        void Accept(byte[] data)
        {
            ObjectId.ValidateHeader(data, format);
            Assert.Equal(new ObjectId(Convert.FromHexString(data)), ObjectId.FromHeader(data, format));
        }

        int width = 2 * format.ByteLength();
        var text = Encoding.ASCII.GetBytes(new string('0', width));
        Reject(text);
        for (int i = 0; i < width; i++)
        {
            text[i] = (byte)(i % 2 == 0 ? 'F' : 'b');
            Accept(text);
            text[i] = (byte)'0';
        }

        // Include valid digits outside the bad byte to exercise the
        // invalid-digit check independently of the all-zero check.
        for (int i = 0; i < width; i++)
            text[i] = "0123456789AbCdEf"u8[i % 16];
        Accept(text);
        Reject(text[..^1]);
        Reject([.. text, (byte)'7']);
        for (int x = 0; x <= byte.MaxValue; x++)
        {
            int i = x % width;
            byte saved = text[i];
            text[i] = (byte)x;
            if (char.IsAsciiHexDigit((char)x))
                Accept(text);
            else
                Reject(text);
            text[i] = saved;
        }
    }

    [Theory]
    [InlineData("blob 01\0x")]
    [InlineData("blob +1\0x")]
    [InlineData("blob -1\0x")]
    [InlineData("blob 0\0x")]
    [InlineData("blob 2\0x")]
    [InlineData("blob 1")]
    [InlineData("blob 9223372036854775808\0")]
    [InlineData("Blob 1\0x")]
    [InlineData("tree \0")]
    public void InvalidCanonicalHeaderOrLength(string input)
    {
        var bytes = Encoding.ASCII.GetBytes(input);
        var id = new ObjectId(SHA1.HashData(bytes));
        Write(id, Compress(bytes));
        Assert.Throws<InvalidDataException>(() => Store(id).TryRead(id, default));
    }

    [Fact]
    public void RejectsWrongHashAndIncompleteOrTrailingCompressedBytes()
    {
        var bytes = "blob 3\0abc"u8.ToArray();
        var id = new ObjectId(SHA256.HashData(bytes));
        var store = Store(id);
        var zlib = Compress(bytes);
        Assert.Null(store.TryRead(id, default));
        Assert.Empty(store.Find(id.ToString()[..4], default));
        foreach (var corrupt in new byte[][] {
            Compress("blob 3\0abd"u8), zlib[..^1], zlib[..^4], zlib[..2], [.. zlib, 0],
            [.. zlib, .. zlib], []
        })
        {
            Write(id, corrupt);
            Assert.Throws<InvalidDataException>(() => store.TryRead(id, default));
        }

        Write(id, zlib);
        Assert.Equal(id, Assert.Single(store.Find(id.ToString()[..4], default)));
        using var valid = store.TryRead(id, default);
        Assert.NotNull(valid);
        Assert.Equal(3, valid.Length);
        Assert.Equal('a', valid.Content.ReadByte());
    }

    [Fact]
    public void LargeObjectsSpillAndReleaseTheirSnapshot()
    {
        byte[] data = new byte[2 * 1024 * 1024];
        data[^1] = 42;
        byte[] bytes = [.. "blob 2097152\0"u8, .. data];
        var id = new ObjectId(SHA1.HashData(bytes));
        Write(id, Compress(bytes));
        var store = Store(id);
        using var obj = store.TryRead(id, default);
        Assert.NotNull(obj);
        var snapshot = Assert.IsType<FileStream>(obj.Content).Name;
        obj.Content.Seek(-1, SeekOrigin.End);
        Assert.Equal(42, obj.Content.ReadByte());
        obj.Dispose();
        Assert.False(File.Exists(snapshot));
        Assert.Throws<ObjectDisposedException>(() => obj.Content.ReadByte());
        Assert.Throws<OperationCanceledException>(() => store.TryRead(id, new CancellationToken(true)));
    }

    [Fact]
    public void VerificationHandlesShortReadsAndPropagatesInterruption()
    {
        var data = "snapshot"u8.ToArray();
        var id = new ObjectId(SHA256.HashData("blob 8\0snapshot"u8));
        using var source = new ShortReads(data);
        using var result = GitObject.ReadVerified(id, GitObjectKind.Blob, data.Length, source, default);
        Assert.Equal(data, Assert.IsType<MemoryStream>(result.Content).ToArray());

        using var cancellation = new CancellationTokenSource();
        using var interrupted = new ShortReads(data, cancellation.Cancel);
        Assert.Throws<OperationCanceledException>(() =>
            GitObject.ReadVerified(id, GitObjectKind.Blob, 2 * 1024 * 1024, interrupted, cancellation.Token));
        Assert.Equal(1, interrupted.Position);
        Assert.True(interrupted.CanRead);

        var fault = new IOException("injected read failure");
        using var failing = new ShortReads(data, () => throw fault);
        Assert.Same(fault, Assert.Throws<IOException>(() =>
            GitObject.ReadVerified(id, GitObjectKind.Blob, 2 * 1024 * 1024, failing, default)));
        Assert.True(failing.CanRead);
    }

    private sealed class ShortReads(byte[] data, Action? onRead = null) : MemoryStream(data)
    {
        public override int Read(Span<byte> buffer)
        {
            int read = base.Read(buffer[..Math.Min(1, buffer.Length)]);
            onRead?.Invoke();
            return read;
        }
    }

    private LooseStore Store(ObjectId id) => new(_root.FullName, id.Format);

    private void Write(ObjectId id, byte[] payload)
    {
        string hex = id.ToString();
        var directory = _root.CreateSubdirectory(hex[..2]);
        File.WriteAllBytes(Path.Combine(directory.FullName, hex[2..]), payload);
    }

    private static byte[] Compress(ReadOnlySpan<byte> bytes)
    {
        using var result = new MemoryStream();
        using (var zlib = new ZLibStream(result, CompressionLevel.Fastest, true))
            zlib.Write(bytes);
        return result.ToArray();
    }
}
