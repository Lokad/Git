"""Opt-in Linux verification with isolated keys, one loopback port and a generated bare repository."""
import os
import pathlib
import pwd
import shlex
import shutil
import socket
import subprocess
import tempfile
import time

example = pathlib.Path(__file__).resolve().parent
user = pwd.getpwuid(os.getuid()).pw_name
if os.getuid() == 0:
    raise RuntimeError("Run as an ordinary user.")

def verify(directory, algorithm):
    root = pathlib.Path(directory)
    env = dict(PATH=os.environ["PATH"], HOME=directory, GIT_CONFIG_NOSYSTEM="1",
               GIT_CONFIG_GLOBAL=os.devnull, DOTNET_CLI_HOME=directory,
               DOTNET_DbgEnableMiniDump="0", COMPlus_DbgEnableMiniDump="0")

    def run(*cmd, data=b""):
        return subprocess.check_output(cmd, cwd=root, env=env, input=data, timeout=30).strip().decode()

    for name in ("server", "client", "wrong"):
        run("ssh-keygen", "-q", "-t", "ed25519", "-N", "", "-f", name)
    fingerprint = run("ssh-keygen", "-lf", "server.pub").split()[1]
    other = run("ssh-keygen", "-lf", "wrong.pub").split()[1]
    (root / "authorized").write_text("restrict " + (root / "client.pub").read_text())
    with socket.socket() as sock:
        sock.bind(("127.0.0.1", 0))
        port = sock.getsockname()[1]
    repo = root / "team's project.git"
    run("git", "init", "-q", "--bare", "-b", "main", "--object-format=" + algorithm, repo)

    def git(*args, data=b""):
        return run("git", "-C", repo, *args, data=data)

    blob = git("hash-object", "-w", "--stdin", data=b"example\n")
    tree = git("mktree", data=f"100644 blob {blob}\treadme\n".encode())
    parents = []
    for i in range(3):
        env["GIT_AUTHOR_DATE"] = env["GIT_COMMITTER_DATE"] = f"{1700000000 + i} +0000"
        tip = git("-c", "user.name=Tester", "-c", "user.email=t@example.org", "commit-tree", tree, "-m", str(i), *parents)
        parents = ["-p", tip]
    git("update-ref", "refs/heads/main", tip)
    # The temporary server accepts only the expected service and this fixture.
    quoted = "'" + str(repo).replace("'", "'\\''") + "'"
    upload = "GIT_PROTOCOL=version=2 git-upload-pack " + quoted
    receive = "git-receive-pack " + quoted
    (root / "serve").write_text(
        "set -eu\nexport GIT_CONFIG_NOSYSTEM=1 GIT_CONFIG_GLOBAL=/dev/null\n" +
        'if test "$SSH_ORIGINAL_COMMAND" = ' + shlex.quote(receive) + "; then\n" +
        "  exec " + shlex.quote(shutil.which("git-receive-pack")) + " " + shlex.quote(str(repo)) + "\nfi\n" +
        'test "$SSH_ORIGINAL_COMMAND" = ' + shlex.quote(upload) + "\n" +
        "export GIT_PROTOCOL=version=2\n" +
        "exec " + shlex.quote(shutil.which("git-upload-pack")) + " " + shlex.quote(str(repo)) + "\n")
    config = root / "server.conf"
    config.write_text(f"""ListenAddress 127.0.0.1
Port {port}
HostKey {root}/server
PidFile {root}/pid
AuthorizedKeysFile {root}/authorized
AllowUsers {user}
AuthenticationMethods publickey
PasswordAuthentication no
KbdInteractiveAuthentication no
PermitRootLogin no
DisableForwarding yes
PermitTTY no
ForceCommand {shutil.which("sh")} {root}/serve
""")
    server = subprocess.Popen([shutil.which("sshd"), "-D", "-e", "-f", config], cwd=root, env=env)
    try:
        for _ in range(100):
            if server.poll() is not None:
                raise RuntimeError("Could not start loopback sshd.")
            if (root / "pid").exists():
                break
            time.sleep(.025)
        for version in (10, 11):
            assembly = example / "bin" / "Release" / f"net{version}.0" / "SshNetExample.dll"
            for key, pin, success in (("client", other, False), ("wrong", fingerprint, False),
                                      ("client", fingerprint, True)):
                target = root / f"checkout-{version}"
                url = f"ssh://{user}@127.0.0.1:{port}{repo.as_posix().replace(' ', '%20')}"
                result = subprocess.run(["dotnet", assembly, url, target, root / key, pin, "--verify-loopback"], cwd=root,
                                        env=env, capture_output=True, timeout=45)
                if success:
                    if result.returncode or result.stdout.decode().strip() != tip:
                        raise RuntimeError(result.stderr.decode()[-1500:])
                    assert (target / "readme").read_bytes() == b"example\n"
                    run("git", "-C", target, "fsck", "--strict")
                elif result.returncode == 0 or target.exists():
                    raise RuntimeError("Unexpected authentication success.")
            git("fsck", "--strict")
            print(f".NET {version} {algorithm} verified authentication, clone, fetch, depth, push, leases and deletion.")
    finally:
        server.terminate()
        server.wait(timeout=10)


for algorithm in ("sha1", "sha256"):
    with tempfile.TemporaryDirectory(prefix="lokad-sshd-", dir=pathlib.Path.home()) as directory:
        verify(directory, algorithm)
