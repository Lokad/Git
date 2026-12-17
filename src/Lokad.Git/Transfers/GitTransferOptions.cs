namespace Lokad.Git;

/// <summary>Borrowed transfer services. The caller retains ownership of all providers.</summary>
public sealed record GitTransferOptions
{
    /// <summary>Required only for SSH URLs. No provider is discovered implicitly.</summary>
    public IGitSshTransport? SshTransport { get; init; }
    /// <summary>Optional source of noninteractive HTTPS credentials.</summary>
    public IGitCredentialProvider? Credentials { get; init; }
    /// <summary>Optional progress in cumulative received pack bytes.</summary>
    public IProgress<long>? Progress { get; init; }
    /// <summary>Return a copy configured with this application-owned SSH provider.</summary>
    public GitTransferOptions WithSshTransport(IGitSshTransport transport) =>
        this with { SshTransport = transport ?? throw new ArgumentNullException(nameof(transport)) };
    internal HttpMessageHandler? HttpHandler { get; init; }
}

/// <summary>HTTPS Basic credentials. The password may be a personal access token.</summary>
public sealed class GitCredential
{
    /// <summary>User name for the requested host.</summary>
    public string User { get; }
    /// <summary>Password or access token.</summary>
    public string Password { get; }
    /// <summary>Construct credentials for HTTPS Basic authentication.</summary>
    public GitCredential(string user, string password)
    {
        ArgumentNullException.ThrowIfNull(user);
        ArgumentException.ThrowIfNullOrEmpty(password);
        if (user.Contains(':') || user.Any(char.IsControl) || password.Any(char.IsControl))
            throw new ArgumentException("Invalid Basic credentials.");
        User = user;
        Password = password;
    }
}

/// <summary>Application-owned credential storage. No credential helpers are executed.</summary>
public interface IGitCredentialProvider
{
    /// <summary>Look up credentials for the repository URI following an authentication challenge.</summary>
    ValueTask<GitCredential?> GetAsync(Uri repository, CancellationToken cancellationToken);
    /// <summary>Record credentials accepted by the service.</summary>
    ValueTask StoreAsync(Uri repository, GitCredential credential, CancellationToken cancellationToken);
    /// <summary>Forget credentials rejected by the service.</summary>
    ValueTask EraseAsync(Uri repository, GitCredential credential, CancellationToken cancellationToken);
}
