# SSH feasibility

Lokad.Git delegates SSH to a caller-provided transport.
An offline probe on Linux x64 (NixOS
26.05) tested framework primitives using ephemeral keys on .NET 10.0.15 and
11.0.0. The results apply to both runtimes except where indicated.

| SSH operation | Framework evidence |
| --- | --- |
| [NIST curve exchange and signatures](https://www.rfc-editor.org/rfc/rfc5656.html) | Two ECDH peers derived matching raw secrets on P-256, P-384 and P-521. ECDSA signatures verified after public key export and import on all three curves. |
| [RSA host or user signatures](https://www.rfc-editor.org/rfc/rfc8332.html) | RSA PKCS#1 v1.5 signing and verification passed with SHA-256 and SHA-512. |
| [OpenSSH packet encryption](https://www.openssh.org/specs.html) | AES-GCM round trips passed with 128- and 256-bit keys. The framework's ChaCha20Poly1305 availability flag alone does not establish SSH packet compatibility. |
| [Curve25519 exchange](https://www.rfc-editor.org/rfc/rfc8731.html) | On .NET 11, two `X25519DiffieHellman` peers derived matching 32-byte secrets. .NET 10 lacks this API. Creating an X25519 key through `ECDiffieHellman` by name or OID threw `PlatformNotSupportedException` on both runtimes. |
| [Ed25519 host or user signatures](https://www.rfc-editor.org/rfc/rfc8709.html) | Neither reference assembly exposed a standalone Ed25519 signature API. Agent signing would still leave host verification unresolved. |
| [Encrypted OpenSSH private keys](https://github.com/openssh/openssh-portable/blob/master/PROTOCOL.key) | Neither reference assembly exposed the bcrypt key derivation function used by this format. |

The first three rows identify candidates for a controlled handshake test.
Keep unsupported algorithms unavailable until a reviewed managed implementation
exists. Before claiming SSH support, verify negotiation, host-key pinning and
opt-in enrollment, explicit key and agent authentication, rekeying, cancellation
and Git transfers against controlled endpoints on Windows and Linux.
