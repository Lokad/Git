"""Compare Lokad.Git and Git CLI on independent disposable repositories."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import tempfile
import threading
import time

os.environ.update(GIT_CONFIG_NOSYSTEM="1", GIT_CONFIG_GLOBAL=os.devnull, GIT_ATTR_NOSYSTEM="1",
                  GIT_AUTHOR_NAME="A", GIT_COMMITTER_NAME="A", GIT_AUTHOR_EMAIL="a@example.org",
                  GIT_COMMITTER_EMAIL="a@example.org", GIT_AUTHOR_DATE="2025-01-01T00:00:00+00:00",
                  GIT_COMMITTER_DATE="2025-01-01T00:00:00+00:00", GIT_OPTIONAL_LOCKS="0")


def git(path, *args, data=None):
    command = ["git", "-C", str(path), "-c", "protocol.version=2",
               "-c", "gc.auto=0", "-c", "maintenance.auto=false", *args]
    return subprocess.check_output(command, input=data).decode().strip()


def tracked(i):
    return f"src/d{i%32}/sub{i//32%4}/lib{i//128%2}/file{i}.txt"


def integrity(path):
    git(path, "fsck", "--strict", "--no-progress", "--no-dangling")


def generate(path, count, files, branches, *, mixed=False):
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
        # Disjoint reports visit a busier stretch of the mixed history.
        edits = 10 if mixed and count // 4 <= i < count // 2 else 1
        for j in range(edits):
            commands.append(f"M 100644 inline {tracked((i - j) % files)}\ndata {len(content)}\n{content}\n")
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


def sample_scratch(directory, done, result):
    # During validation only. Excludes packs staged for final installation.
    peak = 0
    while not done.is_set():
        try:
            peak = max(peak, sum(p.stat().st_size for p in directory.iterdir() if p.is_file()))
        except FileNotFoundError:
            pass  # DeleteOnClose raced the sample.
        done.wait(0.005)
    result["scratch_bytes"] = peak


def check_store(path):
    objects = Path(git(path, "rev-parse", "--absolute-git-dir")) / "objects"
    assert not (objects / "info/alternates").exists()
    assert all(f.stat().st_nlink == 1 for f in objects.rglob("*") if f.is_file())
    selected = git(path, "rev-list", "--objects", "--no-object-names", "--all").splitlines()
    actual = git(path, "cat-file", "--batch-all-objects", "--batch-check=%(objectname)").splitlines()
    assert sorted(selected) == sorted(actual)


class Pair:
    def __init__(self, process, root, layout, series, default_unpack=False):
        self.process, self.root, self.layout, self.series = process, root, layout, series
        self.unpack = [] if default_unpack else ["-c", "fetch.unpackLimit=1"]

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
                git(native, *self.unpack, "fetch", "-q", "--depth=1", "origin", commit)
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
                git(native, *self.unpack, "fetch", "-q", "--prune", *flags, "origin")

        git_first = (self.sample + self.series) % 2 == 0
        for use_git in (git_first, not git_first):
            if use_git:
                start = time.monotonic_ns()
                expected = cli()
                elapsed = (time.monotonic_ns() - start) / 1e6
            else:
                remote = "mirrorm" if source == "mirrorg" else source
                if self.sample == -1 and op in ("bare", "clone") and (self.root / "scratch").exists():
                    done, result = threading.Event(), {}
                    monitor = threading.Thread(target=sample_scratch, args=(self.root / "scratch", done, result))
                    monitor.start()
                    try:
                        row = self.request(op, managed.name, remote, mode, commit)
                    finally:
                        done.set()
                        monitor.join()
                    row.update(result)
                else:
                    row = self.request(op, managed.name, remote, mode, commit)
        if expected is not None:
            assert row["count"] == expected, (case, expected, row)
        if received is not None:
            assert row["objects"] == received, (case, received, row)
        if op in ("bare", "clone", "fetch", "reopen"):
            assert refs(native) == refs(managed), (name, case)
        if op in ("bare", "clone"):
            packs = (managed if op == "bare" else managed / ".git") / "objects" / "pack"
            row["objects"] = row["bytes"] = 0
            for file in packs.glob("*.pack"):
                with file.open("rb") as pack:
                    row["objects"] += int.from_bytes(pack.read(12)[8:], "big")
                    row["bytes"] += os.fstat(pack.fileno()).st_size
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
                    if op in ("bare", "clone"):
                        check_store(path)
        row.pop("items", None)
        row.update(layout=self.layout, series=self.series, sample=self.sample, client=name, case=case,
                   git_first=git_first, git_ms=elapsed, managed_store=storage(managed), git_store=storage(native))
        print(json.dumps(row), flush=True)


def report(path, left, right):
    # The generated subjects, bodies and paths contain no SOH characters.
    raw = git(path, "log", "--no-merges", "-z", "--name-only", "-M50%",
              "--format=%x01%H%x00%an%x00%ae%x00%ai%x00%s%x00%b%x00", left + ".." + right)
    rows = []
    for record in raw.split("\x01")[1:]:
        oid, name, email, date, subject, body, paths = record.split("\0", 6)
        rows.append("\0".join([oid, name, email, date[:-2] + ":" + date[-2:], subject,
                               body.strip(), paths.strip("\0\n")]))
    return rows


def tree_entries(path, commit):
    # Git can quote %(path) even with -z. Plain ls-tree emits raw names.
    records = git(path, "ls-tree", "-rz", commit).split("\0")
    entries = []
    for record in records[:-1]:
        header, name = record.split("\t", 1)
        entries.append(header.rsplit(" ", 1)[1] + " " + name)
    return entries


def mixed_ranges(args, step):
    size, move, jump = (4, 1, 5) if args.small else (200, 10, 250)
    moving = args.count // 4 + size // 2 - step * move
    disjoint = args.count // 2 + size + step * jump
    if disjoint > args.count * 3 // 4:
        raise ValueError("Too many disjoint ranges for this history")
    return (("moving", moving, moving - size), ("disjoint", disjoint, disjoint - size))


def reads(pair, args):
    source = pair.root / "source"
    managed, native = pair.root / "readm", pair.root / "readg"
    if pair.sample == -1:
        # Keep these paths in a bare tree. They need no filesystem support.
        entries = git(source, "ls-tree", "-z", "HEAD")
        blob = git(source, "rev-parse", "HEAD:sample.win")
        for name in ("two words", "a\tb", "a\nb", "café"):
            entries += f"100644 blob {blob}\t{name}\0"
        tree = git(source, "mktree", "-z", data=entries.encode())
        root = git(source, "commit-tree", tree, "-m", "Unmerged root")
        git(source, "tag", "t-unmerged", root)
        for path in (native, managed):
            if path == managed and pair.layout.endswith("-managed"):
                pair.request("bare", path.name, "source", "v2")
            else:
                git(pair.root, "clone", "-q", "--mirror", source.as_uri(), path.name)
            git(path, "commit-graph", "write", "--reachable")
            integrity(path)
        assert refs(native) == refs(managed)

    mixed = pair.layout.startswith("mixed-")

    def compare(op, expected, right, left="source", case=None):
        passes = ("retained", "repeat") if mixed else ("fresh", "retained")
        for lifetime in passes:
            first = (pair.sample + pair.series) % 2 == 0
            for use_git in (first, not first):
                if use_git:
                    start = time.monotonic_ns()
                    reference = expected()
                    elapsed = (time.monotonic_ns() - start) / 1e6
                else:
                    row = pair.request(op, managed.name, left, "retained" if mixed else lifetime, right)
            assert row.pop("items") == reference, (op, lifetime, case)
            row.update(layout=pair.layout, client=lifetime, sample=pair.sample, series=pair.series,
                       case=case or op, git_ms=elapsed, git_first=first, count=len(reference))
            print(json.dumps(row), flush=True)

    if mixed:
        # Advance the tag query one first parent at a time. Interleave
        # overlapping reports with independent ranges on the same reader.
        step = pair.sample + 1
        tip = git(native, "rev-parse", f"main~{args.samples - pair.sample - 1}")
        compare("merged", lambda: git(native, "tag", "--merged", tip, "-l", "t*").splitlines(), tip)
        for case, start, end in mixed_ranges(args, step):
            left = git(native, "rev-parse", f"main~{start}")
            right = git(native, "rev-parse", f"main~{end}")
            compare("report", lambda: report(native, left, right), right, left, case)
        return

    tip = git(native, "rev-parse", "refs/heads/main")
    compare("parents", lambda: git(native, "rev-list", "--first-parent", "-101", "refs/heads/main").splitlines(), tip)
    unmerged = git(native, "rev-parse", "refs/tags/t-unmerged")
    compare("tree", lambda: tree_entries(native, unmerged), unmerged)
    compare("merged", lambda: git(native, "tag", "--merged", tip, "-l", "t*").splitlines(), tip)
    # The second range starts immediately before a merge whose other parent
    # forked before the left endpoint. Alternate endpoints even on warm runs.
    size = min(args.count // 8, 200)
    merge = args.count // 4 - 1
    for i, back in enumerate((size // 2, 1, size * 3 // 4)):
        left = git(native, "rev-parse", f"main~{merge + back}")
        right = git(native, "rev-parse", f"main~{merge + back - size}")
        compare("report", lambda: report(native, left, right), right, left, f"report-{i + 1}")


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


def copies(pair, verify):
    # Both local readers start from byte-identical independent mirrors.
    upstream = pair.root / "updates"
    shutil.copytree(pair.root / "source", upstream)
    mirror = pair.root / "mirrorg"
    git(pair.root, "clone", "-q", "--mirror", upstream.as_uri(), mirror.name)
    other = pair.root / "mirrorm"

    def clone(case, mode="file", op="clone"):
        tip = git(mirror, "rev-parse", "HEAD")
        shutil.copytree(mirror, other)
        pair.run(case, mode, mirror.name, mode, tip, op=op)
        for directory in (other, pair.root / (mode + "m"), pair.root / (mode + "g")):
            shutil.rmtree(directory)

    if not verify:
        clone("one-pack")
        fanout = mirror / "objects/00"
        fanout.mkdir()
        clone("empty-fanout")
        fanout.rmdir()
    for i in range(1 if verify else 8):
        advance(upstream, f"packed {pair.sample} {i}", edit=True)
        git(mirror, *pair.unpack, "fetch", "-q", "origin")
        assert storage(mirror)[0] == i + 2
        if not i:
            if not verify:
                clone("one-edit")
            clone("one-edit", "v2")
            clone("bare", "v2", "bare")
    shutil.rmtree(upstream)
    if verify:
        shutil.rmtree(mirror)
        return
    clone("many-edits")
    advance(mirror, "loose", edit=True)
    clone("loose")
    unused = git(mirror, "hash-object", "-w", "--stdin", data=b"unselected")
    git(mirror, "pack-objects", "--quiet", "objects/pack/pack", data=(unused + "\n").encode())
    (mirror / "objects" / unused[:2] / unused[2:]).unlink()
    clone("unselected")
    # Pruning a ref leaves unreachable objects inside the otherwise
    # useful pack. A separate unselected pack does not exercise this.
    git(mirror, "tag", "-a", "pruned", "-m", "temporary", "HEAD")
    git(mirror, "repack", "-adq")
    clone("repacked")
    git(mirror, "tag", "-d", "pruned")
    clone("pruned-tag")

    # Simulate pruning a branch and replacing an annotated tag. The new
    # pack overlaps the main pack and also contains an unreachable commit.
    old = git(mirror, "commit-tree", "HEAD^{tree}", "-p", "HEAD", "-m", "discarded")
    git(mirror, "update-ref", "refs/heads/obsolete", old)
    git(mirror, "tag", "-a", "moved", "-m", "old", old)
    prior = git(mirror, "rev-parse", "refs/tags/moved")
    git(mirror, "tag", "-f", "-a", "moved", "-m", "new", "HEAD")
    current = git(mirror, "rev-parse", "refs/tags/moved")
    ids = [old, prior, current, git(mirror, "rev-parse", "HEAD")]
    git(mirror, "pack-objects", "--quiet", "objects/pack/pack", data=("\n".join(ids) + "\n").encode())
    for oid in ids[:3]:
        (mirror / "objects" / oid[:2] / oid[2:]).unlink()
    git(mirror, "update-ref", "-d", "refs/heads/obsolete")
    clone("overlap")
    shutil.rmtree(mirror)


def setup(pair, args):
    for name, mode, source in (("mirror", "v2", "source"), ("local", "file", "mirrorg"), ("network", "v2", "source")):
        flags = ["--mirror"] if name == "mirror" else []
        for suffix in "gm":
            path = pair.root / (name + suffix)
            remote = source if suffix == "g" or source == "source" else "mirrorm"
            if suffix == "m" and args.layout == "managed":
                pair.request("bare" if flags else "clone", path.name, remote, mode)
            else:
                git(pair.root, "clone", "-q", *flags, (pair.root / remote).as_uri(), path.name)
                if suffix == "m" and mode == "v2":
                    git(path, "remote", "set-url", "origin", "ssh://git@example.invalid/source")
            if args.commit_graph:
                git(path, "commit-graph", "write", "--reachable")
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
        if args.commit_graph:
            git(source, "commit-graph", "write", "--reachable")
        setup(pair, args)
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
    if args.layout != "full":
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
    if args.layout != "full":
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
                if args.commit_graph:
                    git(path, "commit-graph", "write", "--reachable")
        poll("repacked", 0)
        if not args.commit_graph:
            work("tags", "tags")
            for path in paths:
                git(path, "commit-graph", "write", "--reachable")
        work("tags-graph", "tags")
        if not args.commit_graph:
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
        setting = "full" if layout == "full" or args.verify_connectivity else "default"
        command = ["dotnet", args.client, "--cli-client", root, setting]
        scratch = root / "scratch"
        scratch.mkdir()
        with subprocess.Popen(command, text=True, stdin=subprocess.PIPE, stdout=subprocess.PIPE,
                              env=dict(os.environ, TMPDIR=str(scratch))) as process:
            assert process.stdout.readline().strip() == "ready"
            label = layout + "-verified" if args.verify_connectivity else layout
            if args.default_unpack:
                label += "-default-unpack"
            if args.commit_graph:
                label += "-graph"
            pair = Pair(process, root, label, series, args.default_unpack)
            for pair.sample in range(-1, args.samples):
                if layout == "initial":
                    initial(pair)
                elif layout == "copies":
                    copies(pair, args.verify_connectivity)
                elif layout.startswith(("reads-", "mixed-")):
                    reads(pair, args)
                else:
                    cycle(pair, args)
            process.stdin.close()
            assert process.wait() == 0
    print(json.dumps(dict(verified=label, series=series, cpu=args.cpu)), flush=True)


if __name__ == "__main__":
    if not __debug__:
        raise SystemExit("Validation requires Python assertions")
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("client")
    parser.add_argument("--cpu", type=int, help="Logical CPU for both clients (default: first allowed CPU)")
    parser.add_argument("--layout", choices=["initial", "copies", "git", "managed", "full", "reads-git",
                                             "reads-managed", "mixed-git", "mixed-managed"], default="initial")
    parser.add_argument("--verify-connectivity", action="store_true")
    parser.add_argument("--default-unpack", action="store_true")
    parser.add_argument("--commit-graph", action="store_true")
    parser.add_argument("--small", action="store_true")
    parser.add_argument("--samples", type=int, default=3)
    parser.add_argument("--series", type=int, default=2)
    args = parser.parse_args()
    if args.verify_connectivity and args.layout != "copies":
        parser.error("--verify-connectivity applies to copies")
    if (args.commit_graph or args.default_unpack) and args.layout not in ("git", "managed", "full"):
        parser.error("--default-unpack and --commit-graph apply to incremental cycles")
    if args.samples < 0 or args.series < 1:
        parser.error("Use nonnegative samples and at least one series")
    # Pin before launching either client. Local upload-pack, index-pack and
    # the .NET runtime inherit the same CPU, even across a protocol exchange.
    if not hasattr(os, "sched_getaffinity"):
        parser.error("The paired Git benchmark requires Linux CPU affinity")
    allowed = os.sched_getaffinity(0)
    if args.cpu is None:
        args.cpu = min(allowed)
    if args.cpu not in allowed:
        parser.error(f"CPU {args.cpu} is outside this process's affinity mask")
    os.sched_setaffinity(0, {args.cpu})
    os.environ.update(DOTNET_PROCESSOR_COUNT="1", GIT_CONFIG_COUNT="3",
                      GIT_CONFIG_KEY_0="pack.threads", GIT_CONFIG_VALUE_0="1",
                      GIT_CONFIG_KEY_1="index.threads", GIT_CONFIG_VALUE_1="1",
                      GIT_CONFIG_KEY_2="core.preloadindex", GIT_CONFIG_VALUE_2="false")
    args.count, args.files, branches = (160, 80, 10) if args.small else (36000, 20000, 2000)
    with tempfile.TemporaryDirectory() as tmp:
        seed = Path(tmp) / "seed"
        mixed = args.layout.startswith("mixed-")
        if mixed:
            try:
                mixed_ranges(args, args.samples)
            except ValueError as error:
                parser.error(str(error))
        generate(seed, args.count, args.files, branches, mixed=mixed)
        for series in range(1, args.series + 1):
            measure(args, seed, series, args.layout)
