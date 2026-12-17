# SSH.NET provider

Copy [PinnedSshTransport.cs](PinnedSshTransport.cs) into an application
that references Lokad.Git and SSH.NET 2026.0.0. Only this example
references SSH.NET. The provider pins one host, port, account and
SHA-256 host key fingerprint. Obtain that fingerprint independently.
Each operation opens a separate client and reads an explicit private
key file. This example uses no SSH agent or first-use enrollment.

The example targets a POSIX login shell that accepts the fixed
`GIT_PROTOCOL=version=2` assignment before the Git service command.
Restricted command hosts may need a provider that requests the variable
through the SSH channel instead. Fetch requires Git protocol v2. Push uses
the fixed `git-receive-pack` command with its own capability advertisement.

```csharp
var provider = new PinnedSshTransport(host, port, user, keyFile, fingerprint);
var options = new GitTransferOptions().WithSshTransport(provider);
var repo = await Repository.CloneAsync(url, destination, transfer: options);
```

## Loopback verification

From the repository root on Linux, run as an ordinary user with Git,
Python 3, OpenSSH server and `ssh-keygen` installed.

```sh
dotnet restore examples/SshNet --locked-mode
dotnet build examples/SshNet -c Release --no-restore
python3 examples/SshNet/loopback.py
```

The check binds an ephemeral port on 127.0.0.1. It creates a private
temporary directory under the user's home, generates Ed25519 host and
client keys and limits the test daemon to the fixture's two Git services.
It checks a wrong pin, rejected credentials, a quoted path, bare and
working clones, no-op fetch, forced mirror update and prune, exact fetch,
refusal, deepening and unshallowing. It also pushes a branch and annotated
tag atomically, checks a fresh clone, rejects a stale lease and deletes
the two refs. Both runtimes exercise SHA-1 and SHA-256. Only
unencrypted Ed25519 key files have been qualified here.
