using System.Net;
using System.Net.Http.Headers;
using System.Text;

namespace Lokad.Git;

/// <summary>Authentication was required or supplied credentials were rejected.</summary>
public sealed class GitAuthenticationException : IOException
{
    internal GitAuthenticationException() : base("Git service authentication failed.") { }
}

internal sealed class HttpsConnection : IUploadConnection
{
    private readonly Uri _repository;
    private readonly HttpClient _client;
    private readonly IGitCredentialProvider? _credentials;
    private GitCredential? _credential;
    private HttpResponseMessage? _response;

    internal HttpsConnection(string url, GitTransferOptions options)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
            uri.UserInfo.Length != 0 || uri.Fragment.Length != 0 || uri.Query.Length != 0 || url.Any(char.IsControl))
            throw new ArgumentException("Expected an HTTPS repository URL without embedded credentials or query.");
        _repository = uri;
        _credentials = options.Credentials;
        _client = options.HttpHandler is { } handler ? new HttpClient(handler, disposeHandler: false) :
            new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false });
    }

    public async ValueTask<Stream> ExchangeAsync(ReadOnlyMemory<byte> request, CancellationToken token)
    {
        bool advertise = request.IsEmpty;
        string endpoint = _repository.AbsoluteUri.TrimEnd('/') + (advertise ?
            "/info/refs?service=git-upload-pack" : "/git-upload-pack");
        string expected = "application/x-git-upload-pack-" + (advertise ? "advertisement" : "result");
        for (int attempt = 0; attempt < 2; attempt++)
        {
            _response?.Dispose();
            using var message = new HttpRequestMessage(advertise ? HttpMethod.Get : HttpMethod.Post, endpoint);
            message.Headers.Add("Git-Protocol", "version=2");
            message.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue(expected));
            if (!advertise)
            {
                message.Content = new ReadOnlyMemoryContent(request);
                message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/x-git-upload-pack-request");
            }
            if (_credential != null)
            {
                string basic = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_credential.User}:{_credential.Password}"));
                message.Headers.Authorization = new AuthenticationHeaderValue("Basic", basic);
            }
            _response = await _client.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            if (_response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                if (_credential != null)
                    await _credentials!.EraseAsync(_repository, _credential, token).ConfigureAwait(false);
                else if (_credentials != null && _response.StatusCode == HttpStatusCode.Unauthorized &&
                    _response.Headers.WwwAuthenticate.Any(h => h.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase)))
                {
                    _credential = await _credentials.GetAsync(_repository, token).ConfigureAwait(false);
                    if (_credential != null) continue;
                }
                throw new GitAuthenticationException();
            }
            if (_response.StatusCode != HttpStatusCode.OK)
                throw new HttpRequestException("Git service request failed.", null, _response.StatusCode);
            if (!string.Equals(_response.Content.Headers.ContentType?.MediaType, expected, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("Unexpected smart Git content type.");
            return await _response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        }
        throw new GitAuthenticationException();
    }

    public ValueTask CompleteAsync(CancellationToken token) => _credential == null
        ? ValueTask.CompletedTask : _credentials!.StoreAsync(_repository, _credential, token);

    public ValueTask DisposeAsync()
    {
        _response?.Dispose();
        _client.Dispose();
        return ValueTask.CompletedTask;
    }
}
