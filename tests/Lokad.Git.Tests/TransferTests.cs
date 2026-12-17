using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

public sealed class TransferTests
{
    private static readonly GitIdentity Actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private const string SshUrl = "builder@host.example:team/it's mine.git";
    private const string HttpsUrl = "https://host.example/team/project.git";

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task BothTransportsPublishIndependentClones(bool ssh, bool bare)
    {
        using var source = new ReaderFixture(ssh, true);
        var root = Directory.CreateTempSubdirectory("lokad-protocol-");
        try
        {
            string path = Path.Combine(root.FullName, "copy");
            string url = ssh ? SshUrl : HttpsUrl;
            var script = new Script(source);
            var session = new Session(new UploadPackTests.ShortStream(script.All));
            using var handler = new SmartHttp(script, false, false);
            var options = ssh ? new GitTransferOptions { SshTransport = new Provider(session) }
                : new GitTransferOptions { HttpHandler = handler };
            if (ssh) await Assert.ThrowsAsync<NotSupportedException>(() => Repository.CloneAsync(url, path));
            Assert.Empty(root.EnumerateFileSystemInfos());
            var clone = bare ? await Repository.CloneBareAsync(url, path, transfer: options) :
                await Repository.CloneAsync(url, path, transfer: options);
            Assert.Equal(ssh, session.Disposed);
            Assert.Equal(bare, clone.IsBare);
            Assert.Equal(source.TipId, clone.Resolve("HEAD").ToString());
            Assert.Equal("refs/heads/main", clone.FindReference("HEAD")?.SymbolicTarget);
            Assert.Equal(url, clone.FindRemote("origin")?.StoredUrls.Single());
            if (!bare)
            {
                Assert.Equal("refs/remotes/origin/main", clone.FindUpstream()?.TrackingRef);
                Assert.Equal(ReaderFixture.FileContent, File.ReadAllBytes(Path.Combine(path, ReaderFixture.FilePath)));
            }
        }
        finally { root.Delete(recursive: true); }
    }

    [Fact]
    public async Task CorruptOrRefusedTransferNeverPublishesAClone()
    {
        using var source = new ReaderFixture(false, true);
        var root = Directory.CreateTempSubdirectory("lokad-protocol-");
        try
        {
            string path = Path.Combine(root.FullName, "copy");
            var script = new Script(source);
            script.Replies[2][^6] ^= 128;
            var session = new Session(new MemoryStream(script.All));
            await Assert.ThrowsAsync<InvalidDataException>(() => Repository.CloneAsync(SshUrl, path,
                transfer: new() { SshTransport = new Provider(session) }));
            Assert.True(session.Disposed);
            Assert.Empty(root.EnumerateFileSystemInfos());
            var failed = new Session(new MemoryStream("0014ERR secret-data\n"u8.ToArray()));
            var error = await Assert.ThrowsAsync<GitFetchRejectedException>(() => Repository.CloneAsync(SshUrl, path,
                transfer: new() { SshTransport = new Provider(failed) }));
            Assert.DoesNotContain("secret-data", error.ToString());
            Assert.True(failed.Disposed);
            Assert.Empty(root.EnumerateFileSystemInfos());
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(SshUrl, "host.example", "builder", null, "team/it's mine.git", "git-upload-pack 'team/it'\\''s mine.git'")]
    [InlineData("ssh://git@host.example:2222/a%20b", "host.example", "git", 2222, "/a b", "git-upload-pack '/a b'")]
    [InlineData("ssh://[::1]/a", "::1", null, null, "/a", "git-upload-pack '/a'")]
    [InlineData("user@[::1]:/a", "::1", "user", null, "/a", "git-upload-pack '/a'")]
    [InlineData("git@host:repo; echo $USER", "host", "git", null, "repo; echo $USER", "git-upload-pack 'repo; echo $USER'")]
    public void ParsesSshEndpointsAndQuotesPaths(string url, string host, string? user, int? port, string path, string command)
    {
        Assert.True(GitSshRequest.IsSsh(url));
        var request = GitSshRequest.Parse(url, GitSshService.UploadPack);
        Assert.Equal(host, request.Host);
        Assert.Equal(user, request.User);
        Assert.Equal(port, request.Port);
        Assert.Equal(path, request.Path);
        Assert.Equal(command, request.Command);
        Assert.Equal(2, request.ProtocolVersion);
    }

    [Theory]
    [InlineData("ssh://user:password@host/dir")]
    [InlineData("ssh://host:0/repo")]
    [InlineData("ssh://host/path%0afoo")]
    [InlineData("host:-bad")]
    [InlineData("-option:path")]
    [InlineData("user@host:")]
    [InlineData("user@host:\n")]
    public void RefusesInvalidEndpoints(string url) =>
        Assert.Throws<ArgumentException>(() => GitSshRequest.Parse(url, GitSshService.UploadPack));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task FetchesOverBorrowedProviderWithShortReadsAndSeparateDiagnostics(bool sha256)
    {
        using var remote = new ReaderFixture(sha256, true);
        using var local = new ReaderFixture(sha256, false, empty: true);
        var repo = Repository.Open(local.DirectoryPath);
        repo.SetConfigValues("url", "builder@host.example:", "insteadof", ["corp:"]);
        repo.AddRemote("origin", "corp:team/it's mine.git");
        await Assert.ThrowsAsync<NotSupportedException>(() => repo.FetchAsync("origin", Actor));
        Assert.Empty(Directory.GetFiles(Path.Combine(local.DirectoryPath, "objects/pack")));
        var server = new Script(remote);
        var session = new Session(new UploadPackTests.ShortStream(server.All));
        var provider = new Provider(session);
        var settings = new GitTransferOptions().WithSshTransport(provider);
        var result = await repo.FetchAsync("origin", Actor, transfer: settings);
        Assert.Equal(remote.TipId, result.FetchHead?.ToString());
        Assert.Equal(remote.TipId, repo.Resolve("origin/main").ToString());
        Assert.Equal("team/it's mine.git", provider.Request?.Path);
        Assert.True(session.InputClosed);
        Assert.True(session.Disposed);
        Assert.Equal(session.Errors.Length, session.Errors.Position);
        string sent = Encoding.ASCII.GetString(session.Input.ToArray());
        Assert.Contains("command=ls-refs", sent);
        Assert.Contains("command=fetch", sent);
        Assert.Contains("want " + remote.TipId, sent);
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(9, false)]
    [InlineData(23, true)]
    public async Task ReportsRemoteExitSeparatelyFromTruncatedTransfers(int status, bool truncate)
    {
        using var source = new ReaderFixture(false, true);
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", SshUrl);
        var session = new Session(new MemoryStream(truncate ? [] : new Script(source).All), status);
        var provider = new Provider(session);
        Task Fetch() => repo.FetchAsync("origin", Actor, transfer: new() { SshTransport = provider });
        if (status != 0) Assert.Equal(status, (await Assert.ThrowsAsync<GitSshExitException>(Fetch)).ExitStatus);
        else await Assert.ThrowsAsync<EndOfStreamException>(Fetch);
        Assert.True(session.Disposed);
        Assert.Empty(repo.EnumerateReferences());
        Assert.Empty(Directory.GetFiles(Path.Combine(target.DirectoryPath, "objects/pack")));
    }

    [Fact]
    public async Task CancellationDisposesOnlyTheBlockedChannel()
    {
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", SshUrl);
        using var cancel = new CancellationTokenSource();
        var blocked = new BlockedStream();
        var session = new Session(blocked);
        var fetch = repo.FetchAsync("origin", Actor, transfer: new() { SshTransport = new Provider(session) },
            cancellationToken: cancel.Token);
        await blocked.Started.Task.WaitAsync(TimeSpan.FromSeconds(5));
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => fetch.WaitAsync(TimeSpan.FromSeconds(5)));
        Assert.True(session.Disposed);
        Assert.Empty(repo.EnumerateReferences());
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task SmartHttpsUsesOnlyChallengedCredentialsAndRecordsTheOutcome(bool challenge, bool reject)
    {
        using var source = new ReaderFixture(false, true);
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", HttpsUrl);
        var secrets = new Credentials();
        using var handler = new SmartHttp(new Script(source), challenge, reject);
        var options = new GitTransferOptions { Credentials = secrets, HttpHandler = handler };
        if (reject)
        {
            await Assert.ThrowsAsync<GitAuthenticationException>(() => repo.FetchAsync("origin", Actor, transfer: options));
            Assert.Empty(repo.EnumerateReferences());
        }
        else
        {
            await repo.FetchAsync("origin", Actor, transfer: options);
            Assert.Equal(source.TipId, repo.Resolve("origin/main").ToString());
        }
        Assert.Equal(challenge ? 1 : 0, secrets.Gets);
        Assert.Equal(challenge && !reject ? 1 : 0, secrets.Stores);
        Assert.Equal(reject ? 1 : 0, secrets.Erases);
    }

    private sealed class Credentials : IGitCredentialProvider
    {
        internal int Gets, Stores, Erases;
        public ValueTask<GitCredential?> GetAsync(Uri uri, CancellationToken token)
        {
            Assert.Equal(HttpsUrl, uri.AbsoluteUri);
            Gets++;
            return ValueTask.FromResult<GitCredential?>(new GitCredential("user", "test-token"));
        }
        public ValueTask StoreAsync(Uri uri, GitCredential credential, CancellationToken token)
        {
            Stores++;
            return ValueTask.CompletedTask;
        }
        public ValueTask EraseAsync(Uri uri, GitCredential credential, CancellationToken token)
        {
            Erases++;
            return ValueTask.CompletedTask;
        }
    }

    private sealed class Script
    {
        internal byte[][] Replies { get; }
        internal byte[] All => Replies.SelectMany(x => x).ToArray();
        internal Script(ReaderFixture source)
        {
            var capabilities = new PacketRequest();
            capabilities.Line("version 2");
            capabilities.Line("ls-refs=unborn");
            capabilities.Line("fetch=shallow");
            capabilities.Line("object-format=" + (source.TipId.Length == 40 ? "sha1" : "sha256"));
            var refs = new PacketRequest();
            refs.Line(source.TipId + " HEAD symref-target:refs/heads/main");
            refs.Line(source.TipId + " refs/heads/main");
            byte[] pack = File.ReadAllBytes(Assert.Single(Directory.GetFiles(Path.Combine(source.DirectoryPath, "objects/pack"), "*.pack")));
            using var response = new MemoryStream();
            response.Write("000dpackfile\n0007\u0002ok"u8);
            response.Write(Encoding.ASCII.GetBytes((pack.Length + 5).ToString("x4")));
            response.WriteByte(1);
            response.Write(pack);
            response.Write("0000"u8);
            Replies = [capabilities.Finish().ToArray(), refs.Finish().ToArray(), response.ToArray()];
        }
    }

    private sealed class SmartHttp(Script script, bool challenge, bool reject) : HttpMessageHandler
    {
        private int _step;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            bool get = message.Method == HttpMethod.Get;
            Assert.Equal(HttpsUrl + (get ? "/info/refs?service=git-upload-pack" : "/git-upload-pack"), message.RequestUri?.AbsoluteUri);
            Assert.Equal("version=2", Assert.Single(message.Headers.GetValues("Git-Protocol")));
            if (challenge && (message.Headers.Authorization == null || reject))
            {
                var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                response.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Basic"));
                return Task.FromResult(response);
            }
            if (challenge) Assert.Equal("Basic", message.Headers.Authorization?.Scheme);
            else Assert.Null(message.Headers.Authorization);
            var result = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(script.Replies[_step++]) };
            result.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-" + (get ? "advertisement" : "result"));
            return Task.FromResult(result);
        }
    }

    private sealed class Provider(Session session) : IGitSshTransport
    {
        internal GitSshRequest? Request;
        public ValueTask<IGitSshSession> OpenAsync(GitSshRequest request, CancellationToken token)
        {
            Request = request;
            return ValueTask.FromResult<IGitSshSession>(session);
        }
    }

    private sealed class BlockedStream : MemoryStream
    {
        internal readonly TaskCompletionSource Started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken token = default)
        {
            Started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return 0;
        }
    }

    private sealed class Session(Stream output, int status = 0) : IGitSshSession
    {
        internal readonly MemoryStream Input = new();
        internal readonly MemoryStream Errors = new(new byte[1 << 20]);
        internal bool Disposed, InputClosed;
        public Stream StandardInput => Input;
        public Stream StandardOutput => output;
        public Stream StandardError => Errors;
        public ValueTask CompleteInputAsync(CancellationToken token)
        {
            InputClosed = true;
            return ValueTask.CompletedTask;
        }
        public ValueTask<int> WaitForExitAsync(CancellationToken token)
        {
            Assert.True(InputClosed);
            return ValueTask.FromResult(status);
        }
        public ValueTask DisposeAsync()
        {
            Disposed = true;
            output.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
