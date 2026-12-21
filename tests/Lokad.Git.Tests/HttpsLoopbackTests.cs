using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class HttpsLoopbackTests
{
    [GitTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SmartHttpsExchangesWithIsolatedGitServices(bool sha256)
    {
        using var remote = new ReaderFixture(sha256, false);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256);
        var san = new SubjectAlternativeNameBuilder();
        san.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(san.Build());
        using var generated = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddHours(1));
        // Schannel needs a key container for the server certificate.
        using var certificate = X509CertificateLoader.LoadPkcs12(generated.Export(X509ContentType.Pkcs12), null);
        using var handler = new HttpClientHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, peer, _, errors) =>
                (errors & ~SslPolicyErrors.RemoteCertificateChainErrors) == 0 &&
                peer != null && peer.RawData.AsSpan().SequenceEqual(certificate.RawData)
        };
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = $"https://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/test.git";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var server = ServeAsync(listener, certificate, remote.DirectoryPath, timeout.Token);
        var root = Directory.CreateTempSubdirectory("lokad-https-");
        try
        {
            var options = new GitTransferOptions { HttpHandler = handler };
            var clone = await Repository.CloneAsync(url, Path.Combine(root.FullName, "clone"), transfer: options,
                cancellationToken: timeout.Token);
            Assert.Equal(remote.TipId, clone.Resolve("HEAD").ToString());
            await TransferChecks.VerifyAsync(url, root.FullName, clone, options, timeout.Token);
            await TransferChecks.VerifyPushAsync(url, root.FullName, clone, options, timeout.Token);
            await GitCli.RunAsync(remote.DirectoryPath, "fsck", "--strict");
            foreach (var name in new[] { "mirror", "clone", "exact", "published" })
                await GitCli.RunAsync(Path.Combine(root.FullName, name), "fsck", "--strict");
        }
        finally
        {
            timeout.Cancel();
            root.DeleteFixture();
            try { await server; }
            catch (OperationCanceledException) when (timeout.IsCancellationRequested) { }
        }
    }

    private static async Task ServeAsync(TcpListener listener, X509Certificate2 certificate, string root, CancellationToken token)
    {
        while (true)
        {
            using var client = await listener.AcceptTcpClientAsync(token);
            await using var ssl = new SslStream(client.GetStream());
            await ssl.AuthenticateAsServerAsync(new SslServerAuthenticationOptions { ServerCertificate = certificate }, token);
            byte[] buffer = new byte[16384];
            int length = 0;
            while (length < 4 || !buffer.AsSpan(length - 4, 4).SequenceEqual("\r\n\r\n"u8))
                await ssl.ReadExactlyAsync(buffer.AsMemory(length++, 1), token);
            var headers = Encoding.ASCII.GetString(buffer, 0, length).Split("\r\n");
            bool push = headers[0].Contains("git-receive-pack", StringComparison.Ordinal);
            string service = push ? "receive-pack" : "upload-pack";
            if (!push) Assert.Contains("Git-Protocol: version=2", headers);
            bool advertise = headers[0] == $"GET /test.git/info/refs?service=git-{service} HTTP/1.1";
            if (!advertise) Assert.Equal($"POST /test.git/git-{service} HTTP/1.1", headers[0]);
            string? size = headers.FirstOrDefault(h => h.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase));
            byte[] body = new byte[size == null ? 0 : int.Parse(size[15..])];
            await ssl.ReadExactlyAsync(body, token);
            string[] args = advertise ? [service, "--stateless-rpc", "--advertise-refs", "."] :
                [service, "--stateless-rpc", "."];
            var reply = await GitCli.RunWithInputAsync(root, body, args);
            if (push && advertise)
            {
                var preamble = new PacketRequest();
                preamble.Line("# service=git-receive-pack");
                reply = [.. preamble.Finish().Span, .. reply];
            }
            string type = $"application/x-git-{service}-" + (advertise ? "advertisement" : "result");
            var header = $"HTTP/1.1 200 OK\r\nContent-Type: {type}\r\nContent-Length: {reply.Length}\r\nConnection: close\r\n\r\n";
            await ssl.WriteAsync(Encoding.ASCII.GetBytes(header), token);
            await ssl.WriteAsync(reply, token);
        }
    }
}
