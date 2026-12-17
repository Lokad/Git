using System.Security.Cryptography;
using Lokad.Git;
using Renci.SshNet;

// One approved endpoint. Obtain the host fingerprint independently.
// A fresh connection per operation keeps cancellation local to one channel.
public sealed class PinnedSshTransport : IGitSshTransport
{
    private readonly string _host;
    private readonly int _port;
    private readonly string _user;
    private readonly string _keyFile;
    private readonly byte[] _fingerprint;

    public PinnedSshTransport(string host, int port, string user, string keyFile, string sha256Fingerprint)
    {
        _host = host;
        _port = port;
        _user = user;
        _keyFile = keyFile;
        if (!sha256Fingerprint.StartsWith("SHA256:", StringComparison.Ordinal))
            throw new ArgumentException("Expected a SHA256 host fingerprint.");
        _fingerprint = Convert.FromBase64String(sha256Fingerprint[7..].TrimEnd('=') + "=");
        if (_fingerprint.Length != 32) throw new ArgumentException("Invalid host fingerprint.");
    }

    public async ValueTask<IGitSshSession> OpenAsync(GitSshRequest request, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!string.Equals(request.Host, _host, StringComparison.OrdinalIgnoreCase) || (request.Port ?? 22) != _port ||
            request.User != null && request.User != _user)
            throw new UnauthorizedAccessException("SSH endpoint is outside the configured scope.");
        var key = new PrivateKeyFile(_keyFile);
        SshClient? client = null;
        SshCommand? command = null;
        try
        {
            client = new SshClient(_host, _port, _user, key);
            client.HostKeyReceived += (_, e) =>
                e.CanTrust = CryptographicOperations.FixedTimeEquals(_fingerprint, SHA256.HashData(e.HostKey));
            await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
            // This example targets a POSIX login shell. Only the fixed Git
            // protocol assignment and the library's quoted command are sent.
            string prefix = request.ProtocolVersion == 2 ? "GIT_PROTOCOL=version=2 " : "";
            command = client.CreateCommand(prefix + request.Command);
            var execution = command.ExecuteAsync(cancellationToken);
            return new Session(key, client, command, execution, command.CreateInputStream());
        }
        catch
        {
            command?.Dispose();
            client?.Dispose();
            key.Dispose();
            throw;
        }
    }

    private sealed class Session(PrivateKeyFile key, SshClient client, SshCommand command,
        Task execution, Stream input) : IGitSshSession
    {
        public Stream StandardInput => input;
        public Stream StandardOutput => command.OutputStream;
        public Stream StandardError => command.ExtendedOutputStream;

        public ValueTask CompleteInputAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return input.DisposeAsync();
        }

        public async ValueTask<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            await execution.WaitAsync(cancellationToken).ConfigureAwait(false);
            return command.ExitStatus ?? throw new IOException("SSH connection ended without a remote exit status.");
        }

        public async ValueTask DisposeAsync()
        {
            try
            {
                input.Dispose();
                // Cancel the command before closing its connection. Closing
                // first can lose the channel completion notification.
                if (!execution.IsCompleted) command.CancelAsync(forceKill: false, millisecondsTimeout: 250);
                try { await execution.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); }
                catch (Exception) when (execution.IsCanceled || execution.IsFaulted) { }
                catch (TimeoutException) { client.Disconnect(); }
            }
            finally
            {
                command.Dispose();
                client.Dispose();
                key.Dispose();
            }
        }
    }
}
