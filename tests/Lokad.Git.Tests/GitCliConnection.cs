using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

internal sealed class ShortStream(byte[] bytes) : MemoryStream(bytes, writable: false)
{
    public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default) =>
        base.ReadAsync(buffer[..Math.Min(buffer.Length, 3)], token);
}

// Serve the Git protocols directly against a disposable fixture, without a network server.
internal sealed class GitCliConnection(string root, string service, bool dropReply = false,
    Action? beforeSend = null) : IGitConnection
{
    private Stream? _response;

    public async ValueTask<Stream> ExchangeAsync(ReadOnlyMemory<byte> request, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        _response?.Dispose();
        string[] args = request.IsEmpty
            ? [service, "--stateless-rpc", "--advertise-refs", "."]
            : [service, "--stateless-rpc", "."];
        var bytes = await GitCli.RunWithInputAsync(root, request, args);
        return _response = new ShortStream(bytes);
    }

    public async ValueTask<Stream> SendAsync(Stream commands, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        await commands.CopyToAsync(buffer, token);
        beforeSend?.Invoke();
        var result = await ExchangeAsync(buffer.ToArray(), token);
        if (!dropReply) return result;
        result.Dispose();
        return _response = Stream.Null;
    }

    public ValueTask CompleteAsync(CancellationToken token) => ValueTask.CompletedTask;
    public ValueTask DisposeAsync() => _response?.DisposeAsync() ?? ValueTask.CompletedTask;
}
