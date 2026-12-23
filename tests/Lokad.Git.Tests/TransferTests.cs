using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

public sealed class TransferTests
{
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
            var session = new Session(new ShortStream(script.All));
            using var handler = new SmartHttp(script, false);
            var options = ssh ? new GitTransferOptions { SshTransport = new Provider(session) }
                : new GitTransferOptions { HttpHandler = handler };
            if (ssh) await Assert.ThrowsAsync<NotSupportedException>(() => Repository.CloneAsync(url, path));
            Assert.Empty(root.EnumerateFileSystemInfos());
            var clone = await Repository.CloneAsync(url, path, bare: bare, transfer: options);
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

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task ExactCloneIgnoresBranchesAndTagsNamedAfterTheCommit(bool sha256, bool branch)
    {
        using var source = new ReaderFixture(sha256, true);
        var id = ObjectId.Parse(source.TaggedCommitId);
        string name = (branch ? "refs/heads/" : "refs/tags/") + id;
        var root = Directory.CreateTempSubdirectory("lokad-exact-");
        try
        {
            File.WriteAllText(Path.Combine(source.DirectoryPath, name), source.TipId + "\n");
            var byName = Repository.Clone(source.DirectoryPath, Path.Combine(root.FullName, "named"), id.ToString());
            Assert.Equal(new GitReference("HEAD", ObjectId.Parse(source.TipId), branch ? name : null),
                byName.FindReference("HEAD"));

            var local = Repository.Clone(source.DirectoryPath, Path.Combine(root.FullName, "local"), id);
            var script = new Script(source, extraRef: name);
            var remote = await Repository.CloneAsync(SshUrl, Path.Combine(root.FullName, "network"), id,
                transfer: new() { SshTransport = new Provider(new Session(new MemoryStream(script.All))) });
            foreach (var repo in new[] { local, remote })
            {
                Assert.Equal(new GitReference("HEAD", id, null), repo.FindReference("HEAD"));
                Assert.Empty(repo.Status());
            }
        }
        finally { root.DeleteFixture(); }
    }

    [Fact]
    public async Task NetworkCloneCanRequireCompleteHistoryBeforePublication()
    {
        using var source = new ReaderFixture(false, false);
        PackFixture.Write(Path.Combine(source.DirectoryPath, "objects/pack"), false,
            source.Objects.Where(o => o.Id != source.FirstCommitId).ToArray());
        var root = Directory.CreateTempSubdirectory("lokad-protocol-");
        try
        {
            string path = Path.Combine(root.FullName, "copy");
            Task<Repository> Clone(bool verify) => Repository.CloneAsync(SshUrl, path, bare: true, transfer: new()
            {
                SshTransport = new Provider(new Session(new MemoryStream(new Script(source).All))),
                VerifyCloneConnectivity = verify
            });
            var error = await Assert.ThrowsAsync<GitObjectNotFoundException>(() => Clone(true));
            Assert.Equal(ObjectId.Parse(source.FirstCommitId), error.Id);
            Assert.Empty(root.EnumerateFileSystemInfos());

            var clone = await Clone(false);
            Assert.Equal(source.TipId, clone.Resolve("HEAD").ToString());
            Assert.Throws<GitObjectNotFoundException>(() => clone.ReadCommit(error.Id));
        }
        finally { root.Delete(recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task DefaultNetworkCloneRejectsMissingBranchOrTagTargets(bool tag)
    {
        using var source = new ReaderFixture(false, false);
        string missing = tag ? source.TaggedCommitId : source.TipId;
        PackFixture.Write(Path.Combine(source.DirectoryPath, "objects/pack"), false,
            source.Objects.Where(o => o.Id != missing).ToArray());
        var root = Directory.CreateTempSubdirectory("lokad-protocol-");
        try
        {
            var script = new Script(source, tag ? source.TagId : null);
            var session = new Session(new MemoryStream(script.All));
            var error = await Assert.ThrowsAsync<GitObjectNotFoundException>(() =>
                Repository.CloneAsync(SshUrl, Path.Combine(root.FullName, "copy"), bare: true,
                    transfer: new() { SshTransport = new Provider(session) }));
            Assert.Equal(ObjectId.Parse(missing), error.Id);
            Assert.Empty(root.EnumerateFileSystemInfos());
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
        await Assert.ThrowsAsync<NotSupportedException>(() => repo.FetchAsync("origin", Ada));
        Assert.Empty(Directory.GetFiles(Path.Combine(local.DirectoryPath, "objects/pack")));
        var server = new Script(remote);
        var session = new Session(new ShortStream(server.All));
        var provider = new Provider(session);
        var settings = new GitTransferOptions { SshTransport = provider };
        var result = await repo.FetchAsync("origin", Ada, transfer: settings);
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

    [Fact]
    public async Task RestrictedSshRequiresProtocolV2WithoutChangingTheServiceCommand()
    {
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", "git@host.example:team/repo.git");
        var legacy = new PacketRequest();
        legacy.Line(new string('1', 40) + " HEAD");
        var session = new Session(new MemoryStream(legacy.Finish().ToArray()));
        var provider = new Provider(session);
        await Assert.ThrowsAsync<NotSupportedException>(() =>
            repo.FetchAsync("origin", Ada, transfer: new() { SshTransport = provider }));
        Assert.Equal(2, provider.Request?.ProtocolVersion);
        Assert.Equal("git-upload-pack 'team/repo.git'", provider.Request?.Command);
        Assert.True(session.Disposed);
        Assert.Empty(repo.EnumerateReferences());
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
        Task Fetch() => repo.FetchAsync("origin", Ada, transfer: new() { SshTransport = provider });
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
        var fetch = repo.FetchAsync("origin", Ada, transfer: new() { SshTransport = new Provider(session) },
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
        using var handler = new SmartHttp(new Script(source), challenge,
            reject ? () => new HttpResponseMessage(HttpStatusCode.Unauthorized) : null);
        var options = new GitTransferOptions { Credentials = secrets, HttpHandler = handler };
        if (reject)
        {
            await Assert.ThrowsAsync<GitAuthenticationException>(() => repo.FetchAsync("origin", Ada, transfer: options));
            Assert.Empty(repo.EnumerateReferences());
        }
        else
        {
            await repo.FetchAsync("origin", Ada, transfer: options);
            Assert.Equal(source.TipId, repo.Resolve("origin/main").ToString());
        }
        Assert.Equal(challenge ? 1 : 0, secrets.Gets);
        Assert.Equal(challenge && !reject ? 1 : 0, secrets.Stores);
        Assert.Equal(reject ? 1 : 0, secrets.Erases);
    }

    [Theory]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.Redirect)]
    [InlineData(null)]
    public async Task DeniedAccessOrTransportLossPreservesCredentials(HttpStatusCode? status)
    {
        using var source = new ReaderFixture(false, true);
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", HttpsUrl);
        var secrets = new Credentials();
        using var handler = new SmartHttp(new Script(source), true, () =>
            status.HasValue ? new HttpResponseMessage(status.Value) : throw new HttpRequestException());
        var error = await Assert.ThrowsAsync<HttpRequestException>(() => repo.FetchAsync("origin", Ada,
            transfer: new() { Credentials = secrets, HttpHandler = handler }));
        Assert.Equal(status, error.StatusCode);
        Assert.Equal((1, 0, 0), (secrets.Gets, secrets.Stores, secrets.Erases));
        Assert.Empty(repo.EnumerateReferences());
    }

    [Fact]
    public async Task CancellationDuringBasicRetryPreservesCredentials()
    {
        using var source = new ReaderFixture(false, true);
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", HttpsUrl);
        using var cancel = new CancellationTokenSource();
        var secrets = new Credentials();
        using var handler = new SmartHttp(new Script(source), true, () =>
        {
            cancel.Cancel();
            return new HttpResponseMessage(HttpStatusCode.Unauthorized);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => repo.FetchAsync("origin", Ada,
            transfer: new() { Credentials = secrets, HttpHandler = handler }, cancellationToken: cancel.Token));
        Assert.Equal((1, 0, 0), (secrets.Gets, secrets.Stores, secrets.Erases));
    }

    private static byte[] Advertisement(bool atomic)
    {
        var ad = new PacketRequest();
        ad.Line(new string('0', 40) + " capabilities^{}", "report-status delete-refs object-format=sha1" +
            (atomic ? " atomic" : ""));
        return ad.Finish().ToArray();
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public async Task SshPushNegotiatesAtomicAndKeepsUnconfirmedUpdatesUnknown(bool atomic, bool truncate)
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Open(source.DirectoryPath);
        repo.AddRemote("deploy", SshUrl);
        var status = new PacketRequest();
        status.Line("unpack ok");
        status.Line("ok refs/heads/main");
        byte[] response = truncate ? [] : status.Finish().ToArray();
        var session = new Session(new ShortStream([.. Advertisement(atomic), .. response]));
        var provider = new Provider(session);
        Task<GitPushResult> Push() => repo.PushAsync("deploy", [new("refs/heads/main", repo.Resolve("main"))], Ada,
            new() { Atomic = true }, new() { SshTransport = provider });
        if (!atomic)
        {
            await Assert.ThrowsAsync<NotSupportedException>(Push);
            Assert.Empty(session.Input.ToArray());
        }
        else
        {
            var result = await Push();
            Assert.Equal(truncate ? GitPushStatus.Unknown : GitPushStatus.Updated, Assert.Single(result.Updates).Status);
            Assert.True(session.InputClosed);
            Assert.Contains("report-status atomic", Encoding.ASCII.GetString(session.Input.ToArray()));
        }
        Assert.True(session.Disposed);
        Assert.Equal(GitSshService.ReceivePack, provider.Request?.Service);
        Assert.Equal(0, provider.Request?.ProtocolVersion);
        Assert.Equal("git-receive-pack 'team/it'\\''s mine.git'", provider.Request?.Command);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PushCredentialsBelongToTheEffectiveDestinationAndPostIsNeverRetriedOnLoss(bool drop)
    {
        using var source = new ReaderFixture(false, false);
        var repo = Repository.Open(source.DirectoryPath);
        repo.AddRemote("publish", "https://read.example/team/project.git");
        repo.SetConfigValues("url", "https://host.example/", "pushInsteadOf", ["https://read.example/"]);
        using var handler = new SmartPush(drop);
        var secrets = new Credentials();
        var options = new GitTransferOptions { Credentials = secrets, HttpHandler = handler };
        var result = await repo.PushAsync("publish", [new("refs/heads/main", repo.Resolve("main"))], Ada, transfer: options);
        Assert.Equal(1, handler.Posts);
        Assert.Equal(1, secrets.Gets);
        Assert.Equal(drop ? 0 : 1, secrets.Stores);
        Assert.Equal(0, secrets.Erases);
        var status = Assert.Single(result.Updates);
        Assert.Equal(drop ? GitPushStatus.Unknown : GitPushStatus.Rejected, status.Status);
        Assert.DoesNotContain("private", status.ToString());
    }

    private sealed class SmartPush(bool drop) : HttpMessageHandler
    {
        internal int Posts;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            bool get = message.Method == HttpMethod.Get;
            Assert.Equal(HttpsUrl + (get ? "/info/refs?service=git-receive-pack" : "/git-receive-pack"),
                message.RequestUri?.AbsoluteUri);
            Assert.False(message.Headers.Contains("Git-Protocol"));
            if (message.Headers.Authorization == null)
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                challenge.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Basic"));
                return challenge;
            }
            Assert.Equal("Basic", message.Headers.Authorization.Scheme);
            if (!get)
            {
                Posts++;
                var request = await message.Content!.ReadAsByteArrayAsync(token);
                Assert.True(request.AsSpan().IndexOf("0000PACK"u8) > 0);
                if (drop) throw new HttpRequestException("private diagnostic");
            }
            var report = new PacketRequest();
            report.Line("unpack ok");
            report.Line("ng refs/heads/main private diagnostic");
            var result = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(get ? Advertisement(true) : report.Finish().ToArray())
            };
            result.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-receive-pack-" +
                (get ? "advertisement" : "result"));
            return result;
        }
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

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MissingOrMisadvertisedAnnotationRejectsTheWholeFetch(bool missing)
    {
        using var source = new ReaderFixture(false, true);
        using var target = new ReaderFixture(false, false, empty: true);
        var repo = Repository.Open(target.DirectoryPath);
        repo.AddRemote("origin", SshUrl);
        var server = new Script(source, missing ? new string('1', 40) : source.TagId);
        var session = new Session(new ShortStream(server.All));
        var settings = new GitTransferOptions { SshTransport = new Provider(session) };
        if (missing)
            await Assert.ThrowsAsync<GitObjectNotFoundException>(() => repo.FetchAsync("origin", Ada, transfer: settings));
        else
            await Assert.ThrowsAsync<InvalidDataException>(() => repo.FetchAsync("origin", Ada, transfer: settings));
        Assert.Empty(repo.EnumerateReferences());
        Assert.False(File.Exists(Path.Combine(target.DirectoryPath, "FETCH_HEAD")));
        Assert.Empty(Directory.GetFiles(Path.Combine(target.DirectoryPath, "objects/pack")));
    }

    private sealed class Script
    {
        internal byte[][] Replies { get; }
        internal byte[] All => Replies.SelectMany(x => x).ToArray();
        internal Script(ReaderFixture source, string? tag = null, string? extraRef = null)
        {
            var capabilities = new PacketRequest();
            capabilities.Line("version 2");
            capabilities.Line("ls-refs=unborn");
            capabilities.Line("fetch=shallow");
            capabilities.Line("object-format=" + (source.TipId.Length == 40 ? "sha1" : "sha256"));
            var refs = new PacketRequest();
            refs.Line(source.TipId + " HEAD symref-target:refs/heads/main");
            refs.Line(source.TipId + " refs/heads/main");
            if (extraRef != null) refs.Line(source.TipId + " " + extraRef);
            if (tag != null) refs.Line($"{tag} refs/tags/release peeled:{source.TipId}");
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

    private sealed class SmartHttp(Script script, bool challenge, Func<HttpResponseMessage>? retry = null) : HttpMessageHandler
    {
        private int _step;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken token)
        {
            bool get = message.Method == HttpMethod.Get;
            Assert.Equal(HttpsUrl + (get ? "/info/refs?service=git-upload-pack" : "/git-upload-pack"), message.RequestUri?.AbsoluteUri);
            Assert.Equal("version=2", Assert.Single(message.Headers.GetValues("Git-Protocol")));
            if (challenge && message.Headers.Authorization == null)
            {
                var response = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                response.Headers.WwwAuthenticate.Add(new AuthenticationHeaderValue("Basic"));
                return Task.FromResult(response);
            }
            if (challenge) Assert.Equal("Basic", message.Headers.Authorization?.Scheme);
            else Assert.Null(message.Headers.Authorization);
            if (retry != null) return Task.FromResult(retry());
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
