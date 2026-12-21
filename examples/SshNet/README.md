# SSH.NET provider

Copy [PinnedSshTransport.cs](PinnedSshTransport.cs) into an application
that references Lokad.Git and SSH.NET 2026.0.0. Only the example needs
SSH.NET. The provider pins one host, port, user and host key. Obtain the
`SHA256:…` fingerprint independently before connecting.

```csharp
var provider = new PinnedSshTransport(host, port, user, keyFile, fingerprint);
var options = new GitTransferOptions { SshTransport = provider };
var repo = await Repository.CloneAsync(url, destination, transfer: options);
```

Each operation opens a separate client using an explicit private key.
The example uses a POSIX login shell to set `GIT_PROTOCOL=version=2`
for clone and fetch. Restricted hosts may require a provider that sets
this variable through the SSH channel. Push uses `git-receive-pack`.
The application owns the provider. Lokad.Git closes each session.

## Loopback verification

On Linux, install Git, Python 3, OpenSSH server and `ssh-keygen`. Run
as an ordinary user from the repository root.

```sh
dotnet restore examples/SshNet --locked-mode
dotnet build examples/SshNet -c Release --no-restore
python3 examples/SshNet/loopback.py
```

The check runs a temporary server on `127.0.0.1` with generated host and
client keys. It exercises rejected pins and credentials, quoted paths,
clones, mirror updates, shallow fetches, atomic pushes, leases and deletion.
Both .NET targets run with SHA-1 and SHA-256 repositories. The example
has been tested with unencrypted Ed25519 keys only.
