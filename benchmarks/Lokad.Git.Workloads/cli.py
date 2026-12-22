"""Compare Lokad.Git and Git CLI on independent disposable repositories."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import time

os.environ.update(GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull, GIT_ATTR_NOSYSTEM="1",
                  GIT_AUTHOR_NAME="A", GIT_COMMITTER_NAME="A", GIT_AUTHOR_EMAIL="a@example.org",
                  GIT_COMMITTER_EMAIL="a@example.org", GIT_AUTHOR_DATE="2025-01-01T00:00:00+00:00",
                  GIT_COMMITTER_DATE="2025-01-01T00:00:00+00:00", GIT_OPTIONAL_LOCKS="0")


def git(path, *args, data=None):
    command = ["git", "-C", str(path), "-c", "protocol.version=2", "-c", "fetch.unpackLimit=1",
               "-c", "gc.auto=0", "-c", "maintenance.auto=false", *args]
    return subprocess.check_output(command, input=data).decode().strip()


def tracked(i):
    return f"src/d{i%32}/sub{i//32%4}/lib{i//128%2}/file{i}.txt"


def integrity(path):
    git(path, "fsck", "--strict", "--no-progress", "--no-dangling")


def generate(path, count, files, branches):
    path.mkdir()
    git(path, "init", "-q", "--bare", "-b", "main")
    common = "".join(hashlib.sha256(str(i).encode()).hexdigest() + "\n" for i in range(10))
    commands = []
    for i in range(count):
        content = common + f"{i}\n"
        commit = f"committer A <a@example.org> {1700000000 + i} +0000\ndata 2\nX\n"
        side = i and i % (count // 4) == 0
        if side:
            commands.append(f"commit refs/heads/side\nmark :{count+i}\n{commit}from :{i-2}\n\n")
        commands.append(f"commit refs/heads/main\nmark :{i+1}\n{commit}")
        if side:
            commands.append(f"merge :{count+i}\n")
        if not i:
            for name, text in [(".gitattributes", "*.txt text eol=lf\n*.win text eol=crlf\n"),
                               (".gitignore", "ignored/\n"), ("sample.win", "line\n")]:
                commands.append(f"M 100644 inline {name}\ndata {len(text)}\n{text}\n")
        commands.append(f"M 100644 inline {tracked(i % files)}\ndata {len(content)}\n{content}\n")
    for i in range(branches):
        commands.append(f"reset refs/heads/b{i:04}\nfrom :{i+1}\n\n")
    for i in range(0, count, count // 40):
        commands.append(f"reset refs/tags/t{i:05}\nfrom :{i+1}\n\n")
    git(path, "fast-import", "--quiet", data="".join(commands).encode())
    git(path, "repack", "-adq")
    git(path, "pack-refs", "--all")
    integrity(path)


def refs(path):
    return git(path, "for-each-ref", "--format=%(refname) %(objectname) %(*objectname)")


def storage(path):
    directory = (path / ".git" if (path / ".git").exists() else path) / "objects" / "pack"
    packs = list(directory.glob("*.pack"))
    return len(packs), sum(f.stat().st_size for f in directory.glob("*") if f.suffix in (".idx", ".pack"))


def check_checkout(path, commit, *, detached=True):
    assert git(path, "rev-parse", "HEAD") == commit
    if detached:
        assert (path / ".git/HEAD").read_text().strip() == commit
    assert (path / "sample.win").read_bytes() == b"line\r\n"
    git(path, "diff", "--cached", "--exit-code", "--quiet", "HEAD")
    git(path, "diff", "--exit-code", "--quiet")


class Pair:
    def __init__(self, process, root, layout, series):
        self.process, self.root, self.layout, self.series = process, root, layout, series

    def request(self, op, name, source, mode, commit=""):
        print(op, name, source, mode, commit, file=self.process.stdin, flush=True)
        response = self.process.stdout.readline()
        if not response:
            raise RuntimeError(f"Managed client stopped during {name} {op}")
        return json.loads(response)

    def run(self, case, name, source, mode, commit="", *, op="fetch", received=None):
        managed, native = self.root / (name + "m"), self.root / (name + "g")
        url = (self.root / source).as_uri()

        def cli():
            if op in ("bare", "clone"):
                git(self.root, "clone", "-q", *(["--mirror"] if op == "bare" else []), url, native.name)
            elif op in ("snapshot", "shallow"):
                if op == "snapshot":
                    git(self.root, "init", "-q", "-b", "main", native.name)
                    git(native, "remote", "add", "origin", url)
                git(native, "fetch", "-q", "--depth=1", "origin", commit)
                git(native, "checkout", "--detach", "-q", commit)
            elif op == "refs":
                return len(git(native, "for-each-ref", "--format=%(refname) %(objectname)").splitlines())
            elif op == "tags":
                return len(git(native, "tag", "--merged", commit).splitlines())
            elif op == "reset":
                git(native, "reset", "-q", "--hard", commit)
            elif op == "checkout":
                git(native, "checkout", "--detach", "-q", commit)
            elif op == "clean":
                git(native, "clean", "-q", "-fdx")
            elif op == "diff":
                git(native, "diff", "--ignore-cr-at-eol", "--exit-code", "--quiet")
                return 0
            else:
                flags = ["--force", "--tags"] if name == "mirror" else []
                git(native, "fetch", "-q", "--prune", *flags, "origin")

        git_first = (self.sample + self.series) % 2 == 0
        for use_git in (git_first, not git_first):
            if use_git:
                start = time.monotonic_ns()
                expected = cli()
                elapsed = (time.monotonic_ns() - start) / 1e6
            else:
                remote = "mirrorm" if source == "mirrorg" else source
                row = self.request(op, managed.name, remote, mode, commit)
        if expected is not None:
            assert row["count"] == expected, (case, expected, row)
        if received is not None:
            assert row["objects"] == received, (case, received, row)
        if op in ("bare", "clone", "fetch", "reopen"):
            assert refs(native) == refs(managed), (name, case)
        if op in ("bare", "clone"):
            packs = (managed if op == "bare" else managed / ".git") / "objects" / "pack"
            with next(packs.glob("*.pack")).open("rb") as pack:
                row["objects"] = int.from_bytes(pack.read(12)[8:], "big")
                row["bytes"] = os.fstat(pack.fileno()).st_size
        if op in ("clone", "bare", "snapshot", "shallow"):
            for path in (managed, native):
                if op == "bare":
                    assert git(path, "rev-parse", "HEAD") == commit
                else:
                    check_checkout(path, commit, detached=op != "clone")
                if op in ("snapshot", "shallow"):
                    assert git(path, "rev-list", "--count", "HEAD") == "1"
                if self.sample == -1:
                    integrity(path)
        row.update(layout=self.layout, series=self.series, sample=self.sample, client=name, case=case,
                   git_first=git_first, git_ms=elapsed, managed_store=storage(managed), git_store=storage(native))
        print(json.dumps(row), flush=True)


def initial(pair):
    tip = git(pair.root / "source", "rev-parse", "HEAD")
    older = git(pair.root / "source", "rev-parse", "HEAD~2")
    for name, source, mode, op in (("mirror", "source", "v2", "bare"), ("local", "mirrorg", "file", "clone")):
        pair.run(op, name, source, mode, tip, op=op)
        for case in ("first", "refs", "warm", "reopen"):
            pair.run(case, name, source, mode, op=case if case in ("refs", "reopen") else "fetch")
    for mode in ("file", "v2"):
        pair.run("snapshot", mode, "source", mode, older, op="snapshot")
        pair.run("shallow", mode, "source", mode, tip, op="shallow")
    for name in ("local", "mirror", "file", "v2"):
        for suffix in "mg":
            shutil.rmtree(pair.root / (name + suffix))


def setup(pair):
    for name, mode, source in (("mirror", "v2", "source"), ("local", "file", "mirrorg"), ("network", "v2", "source")):
        flags = ["--mirror"] if name == "mirror" else []
        for suffix in "gm":
            path = pair.root / (name + suffix)
            remote = source if suffix == "g" or source == "source" else "mirrorm"
            if suffix == "m" and pair.layout == "managed":
                pair.request("bare" if flags else "clone", path.name, remote, mode)
            else:
                git(pair.root, "clone", "-q", *flags, (pair.root / remote).as_uri(), path.name)
                if suffix == "m" and mode == "v2":
                    git(path, "remote", "set-url", "origin", "ssh://git@example.invalid/source")
        pair.run("first", name, source, mode, received=0)


def advance(path, label, edit=False):
    tree = "HEAD^{tree}"
    if edit:
        git(path, "read-tree", "HEAD")
        blob = git(path, "hash-object", "-w", "--stdin", data=f"edit {label}\n".encode())
        git(path, "update-index", "--cacheinfo", f"100644,{blob},{tracked(3)}")
        tree = git(path, "write-tree")
    tip = git(path, "commit-tree", tree, "-p", "HEAD", "-m", label)
    git(path, "update-ref", "refs/heads/main", tip)
    return tip


def cycle(pair, args):
    source = pair.root / "source"
    paths = [pair.root / ("local" + suffix) for suffix in "mg"]
    clients = [("mirror", "source", "v2"), ("local", "mirrorg", "file"), ("network", "source", "v2")]

    def poll(case, received, op="fetch"):
        for client in clients:
            pair.run(case, *client, op=op, received=received)

    def work(case, op):
        pair.run(case, "local", "mirrorg", "file", tip, op=op)

    def timestamps():
        result = []
        for path in paths:
            for i in range(args.files):
                if i not in (0, 3):
                    stat = (path / tracked(i)).stat()
                    result.append((stat.st_ino, stat.st_mtime_ns))
        return result

    if pair.sample == -1:
        setup(pair)
    poll("warm", 0)
    pair.run("refs", *clients[0], op="refs")
    label = str(pair.sample + 1)
    tip = advance(source, label, edit=True)
    poll("edit", 7)
    before = timestamps()
    work("checkout", "checkout")
    work("diff-checkout", "diff")
    for path in paths:
        check_checkout(path, tip)
        assert (path / tracked(3)).read_text() == "edit " + label + "\n"
        (path / tracked(0)).write_text("dirty")
        for directory in ("junk", "ignored"):
            (path / directory).mkdir()
            (path / directory / "file").write_text("temporary")
    work("dirty-reset", "reset")
    work("diff-reset", "diff")
    work("clean-reset", "reset")
    if pair.layout != "full":
        work("detach-same", "checkout")
        work("clean-after-checkout", "reset")
        for path in paths:
            (path / tracked(0)).write_text("dirty")
        work("dirty-after-reset", "reset")
    work("clean", "clean")
    for path in paths:
        check_checkout(path, tip)
        assert not git(path, "status", "--porcelain", "--ignored")
        assert (path / tracked(0)).read_bytes() == git(source, "show", "HEAD:" + tracked(0)).encode() + b"\n"
    assert timestamps() == before
    if pair.layout != "full":
        for case, target in [("tip", "HEAD"), ("parent", "HEAD~1"), ("distant", f"HEAD~{args.count//2}"),
                             ("simultaneous", "HEAD~4")]:
            if case == "simultaneous":
                advance(source, "advance" + label)
            git(source, "tag", "-a", case + label, "-m", case, target)
            poll(case, 2 if case == "simultaneous" else 1)
            if case == "parent":
                poll("aftertag", 0)
        advance(source, "same" + label)
        poll("same", 1)
        poll("reopen", 0, "reopen")
        for name, _, _ in clients:
            for suffix in "mg":
                path = pair.root / (name + suffix)
                git(path, "repack", "-adq")
        poll("repacked", 0)
        work("tags", "tags")
        for path in paths:
            git(path, "commit-graph", "write", "--reachable")
        work("tags-graph", "tags")
        for path in paths:
            (path / ".git/objects/info/commit-graph").unlink()
    if pair.sample in (-1, args.samples - 1):
        for name, _, _ in clients:
            for suffix in "mg":
                integrity(pair.root / (name + suffix))


def measure(args, seed, series, layout):
    with tempfile.TemporaryDirectory() as tmp:
        root = Path(tmp).resolve()
        shutil.copytree(seed, root / "source")
        command = ["dotnet", args.client, "--cli-client", root, "full" if layout == "full" else "default"]
        with subprocess.Popen(command, text=True, stdin=subprocess.PIPE, stdout=subprocess.PIPE) as process:
            assert process.stdout.readline().strip() == "ready"
            pair = Pair(process, root, layout, series)
            for pair.sample in range(-1, args.samples):
                if layout == "initial":
                    initial(pair)
                else:
                    cycle(pair, args)
            process.stdin.close()
            assert process.wait() == 0
    print(json.dumps(dict(verified=layout, series=series)), flush=True)


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Validation requires Python assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("client")
    parser.add_argument("--layout", choices=["initial", "git", "managed", "full"], default="initial")
    parser.add_argument("--small", action="store_true")
    parser.add_argument("--samples", type=int, default=3)
    parser.add_argument("--series", type=int, default=2)
    args = parser.parse_args()
    if args.samples < 0 or args.series < 1:
        parser.error("Use nonnegative samples and at least one series")
    args.count, args.files, branches = (160, 80, 10) if args.small else (36000, 20000, 2000)
    with tempfile.TemporaryDirectory() as tmp:
        seed = Path(tmp) / "seed"
        generate(seed, args.count, args.files, branches)
        for series in range(1, args.series + 1):
            measure(args, seed, series, args.layout)
