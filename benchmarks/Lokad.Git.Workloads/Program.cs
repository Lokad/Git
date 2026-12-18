using System.Diagnostics;
using System.Globalization;
using System.IO.Enumeration;
using System.Runtime.InteropServices;
using Lokad.Git;
using Lokad.Git.Benchmarks;
using Lokad.Git.Fixtures;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
if (args is ["--prepare-range-packs", var exportDirectory])
{
    RangePacks.Export(exportDirectory);
    return;
}
if (args is ["--startup-request", var directory])
{
    StartupWorkload.Request(directory);
    return;
}
bool compare = false, reverse = false, parallel = false, smoke = false, sha256 = false, git = false, large = false;
int seed = 1729, samples = 32;
string? snapshot = null;
string[] filters = ["*"];
for (int i = 0; i < args.Length; i++)
{
    switch (args[i])
    {
        case "--smoke": smoke = true; break;
        case "--sha256": sha256 = true; break;
        case "--snapshot": snapshot = Path.GetFullPath(args[++i]); break;
        case "--compare-replay": compare = true; break;
        case "--reverse": reverse = true; break;
        case "--git": git = true; break;
        case "--parallel": parallel = true; break;
        case "--large": large = true; break;
        case "--samples": samples = int.Parse(args[++i]); break;
        case "--seed": seed = int.Parse(args[++i]); break;
        case "--filter": filters = args[++i].Split(','); break;
        default: throw new ArgumentException($"Unknown argument {args[i]}.");
    }
}
ArgumentOutOfRangeException.ThrowIfNegativeOrZero(samples);
Console.WriteLine($"# v1 {RuntimeInformation.FrameworkDescription} {RuntimeInformation.RuntimeIdentifier} " +
    $"seed={seed} sha256={sha256} processors={Environment.ProcessorCount}");
if (compare)
{
    if (parallel || large || sha256 || snapshot != null || args.Contains("--filter") || args.Contains("--samples"))
        throw new ArgumentException("Native replay uses SHA-1 and a fixed sequence.");
    ReplayComparison.Run(seed, smoke, git, reverse);
    return;
}
if (reverse) throw new ArgumentException("--reverse requires --compare-replay.");
if (!smoke) Console.WriteLine("case,request,ns,allocated_B,gen0,gen1,gen2,working_set_B");
int selected = 0;
bool Include(string label)
{
    if (!filters.Any(f => FileSystemName.MatchesSimpleExpression(f, label, ignoreCase: false))) return false;
    selected++;
    return true;
}

ReaderFixture Empty() => new(sha256, false, empty: true);
Workloads Generate(ReaderFixture fixture) => new(fixture, sha256, seed);

void Measure<T>(string label, Func<T> read, Action<int, T> check, Action<int>? prepare = null, int? count = null)
{
    if (smoke) return;
    var metrics = new (double Ns, long Bytes, int Gen0, int Gen1, int Gen2, long WorkingSet)[count ?? samples];
    for (int i = 0; i < metrics.Length; i++)
    {
        prepare?.Invoke(i);
        int gen0 = GC.CollectionCount(0), gen1 = GC.CollectionCount(1), gen2 = GC.CollectionCount(2);
        long bytes = GC.GetAllocatedBytesForCurrentThread();
        long start = Stopwatch.GetTimestamp();
        var result = read();
        double ns = (Stopwatch.GetTimestamp() - start) * (1e9 / Stopwatch.Frequency);
        bytes = GC.GetAllocatedBytesForCurrentThread() - bytes;
        metrics[i] = (ns, bytes, GC.CollectionCount(0) - gen0, GC.CollectionCount(1) - gen1,
            GC.CollectionCount(2) - gen2, Environment.WorkingSet);
        check(i, result);
    }
    for (int i = 0; i < metrics.Length; i++)
    {
        var m = metrics[i];
        Console.WriteLine($"{label},{i},{m.Ns:F0},{m.Bytes},{m.Gen0},{m.Gen1},{m.Gen2},{m.WorkingSet}");
    }
}

void Run<T>(string label, Func<T> read, Func<T, bool> matches)
{
    void Check(int _, T result)
    {
        if (!matches(result)) throw new InvalidDataException($"Incorrect result for {label}.");
    }
    for (int i = 0; i < 3; i++) Check(i, read());
    Console.WriteLine($"# verified {label}");
    Measure(label, read, Check);
}

if (snapshot != null)
{
    if (parallel || large || sha256 || git || args.Contains("--filter"))
        throw new ArgumentException("Local snapshots use their own workloads, Git oracle and object format.");
    var oracle = new LocalSnapshot(snapshot);
    var tip = oracle.History[0];
    Run("snapshot-history", () => Repository.Open(snapshot).WalkFirstParent(tip, int.MaxValue)
        .Select(c => c.Id).ToArray(), actual => actual.SequenceEqual(oracle.History));
    Run("snapshot-reachable", () => Repository.Open(snapshot).WalkHistory(tip)
        .Select(c => c.Id).ToArray(), actual => actual.Length == oracle.Reachable.Count && oracle.Reachable.SetEquals(actual));
    if (oracle.Range.Count > 0)
    {
        // Merges can bring in more than 100 commits. As for the full
        // walk, compare membership and count independently of date order.
        Run("snapshot-range", () => Repository.Open(snapshot).WalkRange(oracle.History[100], tip)
            .Select(c => c.Id).ToArray(), actual => actual.Length == oracle.Range.Count && oracle.Range.SetEquals(actual));
    }
    Run("snapshot-tree", () => Repository.Open(snapshot).EnumerateFiles(tip).ToArray(),
        actual => actual.SequenceEqual(oracle.Files));
    var shuffled = oracle.Files.ToArray();
    new Random(seed).Shuffle(shuffled);
    var lookups = shuffled.Take(4096).ToArray();
    var entries = new GitTreeEntry?[lookups.Length];
    var reader = Repository.Open(snapshot);
    Run("snapshot-paths", () =>
    {
        for (int i = 0; i < lookups.Length; i++)
            entries[i] = reader.FindEntry(tip, lookups[i].Path);
        return entries;
    }, actual => actual.SequenceEqual(lookups.Cast<GitTreeEntry?>()));
    if (oracle.Blobs.Length > 0)
    {
        var buffers = oracle.Blobs.Select(b => new byte[b.Bytes.Length]).ToArray();
        Run("snapshot-blobs", () =>
        {
            for (int i = 0; i < buffers.Length; i++)
            {
                using var obj = reader.ReadObject(oracle.Blobs[i].Id);
                if (obj.Length != buffers[i].Length) throw new InvalidDataException("Incorrect snapshot blob length.");
                obj.Content.ReadExactly(buffers[i]);
            }
            return buffers;
        }, actual => actual.Select((bytes, i) => bytes.AsSpan().SequenceEqual(oracle.Blobs[i].Bytes)).All(ok => ok));
    }
    return;
}

if (parallel || smoke)
{
    foreach (int workers in new[] { 1, 2, 4 })
    foreach (bool shared in new[] { false, true })
    foreach (bool same in new[] { false, true })
    {
        string name = $"{(shared ? "shared" : "private")}-{(same ? "same" : "disjoint")}-{workers}";
        if (!Include(name)) continue;
        using var fixture = Empty();
        SharedReaders.Run(name, Generate(fixture), workers, shared, same, smoke ? 8 : samples, smoke);
    }
    if (large || smoke)
    {
        if (Include("concurrent-refs")) ConcurrentStorage.PackedRefs(sha256, samples, smoke);
        if (Include("concurrent-repack"))
        {
            using var fixture = Empty();
            ConcurrentStorage.Repack(fixture, Generate(fixture), samples, smoke);
        }
        if (Include("concurrent-spill"))
        {
            using var fixture = Empty();
            var data = Generate(fixture).BinaryFile(smoke ? (1 << 20) + 1 : 2 << 20);
            ConcurrentStorage.Spill("concurrent-spill", fixture, data.Entry.Id, data.Bytes, samples, smoke);
        }
        if (Include("concurrent-delta"))
        {
            using var fixture = Empty();
            var blob = BlobCase.Cases.Single(b => b.Name == "mixed8spill");
            if (smoke) blob = blob with { Size = (1 << 20) + 1, Depth = 4 };
            var (id, bytes) = blob.Prepare(fixture, sha256, seed);
            ConcurrentStorage.Spill("concurrent-delta", fixture, id, bytes, samples, smoke);
        }
        if (Include("concurrent-cancel"))
        {
            using var fixture = Empty();
            ConcurrentStorage.Cancel(Generate(fixture), samples, smoke);
        }
    }
    if (parallel && !smoke)
    {
        if (selected == 0) throw new ArgumentException("No matching workloads.");
        return;
    }
}

if (Include("startup"))
{
    using var fixture = new ReaderFixture(sha256, true);
    StartupWorkload.Run(fixture, samples, smoke);
}

foreach (bool bare in new[] { true, false })
{
    string label = bare ? "write-init-bare" : "write-init-working";
    if (!Include(label)) continue;
    using var fixture = Empty();
    var options = new RepositoryInitOptions
    {
        Bare = bare,
        Format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1
    };
    string root = Path.Combine(fixture.DirectoryPath, "project");
    Run(label, () => Repository.Init(root, options), repo =>
    {
        bool ok = repo.Format == options.Format && repo.IsBare == bare &&
            repo.FindReference("HEAD") == new GitReference("HEAD", null, "refs/heads/main") &&
            !repo.EnumerateReferences().Any();
        Directory.Delete(root, recursive: true);
        return ok;
    });
}

foreach (int size in new[] { 4096, 2 << 20 })
{
    string label = $"write-blob-{size}";
    if (!Include(label)) continue;
    using var fixture = Empty();
    var repo = Repository.Open(fixture.DirectoryPath);
    byte[] data = new byte[size], buffer = new byte[size];
    new Random(seed).NextBytes(data);
    var hex = PackFixture.Blob(data, sha256).Id;
    var expected = ObjectId.Parse(hex);
    string path = Path.Combine(fixture.DirectoryPath, "objects", hex[..2], hex[2..]);
    Run(label, () => repo.WriteObject(GitObjectKind.Blob, data, expected), id =>
    {
        using var obj = repo.ReadObject(id);
        obj.Content.ReadExactly(buffer);
        File.Delete(path);
        return id == expected && obj.Kind == GitObjectKind.Blob && obj.Length == size &&
            buffer.AsSpan().SequenceEqual(data);
    });
}

foreach (bool bare in new[] { true, false })
{
    string label = bare ? "clone-bare" : "clone-working";
    if (!Include(label)) continue;
    using var fixture = new ReaderFixture(sha256, true);
    var parent = Directory.CreateTempSubdirectory("lokad-clone-");
    try
    {
        string destination = Path.Combine(parent.FullName, "copy");
        Run(label, () => bare ? Repository.CloneBare(fixture.DirectoryPath, destination) :
            Repository.Clone(fixture.DirectoryPath, destination), repo =>
        {
            bool ok = repo.IsBare == bare && (bare || File.ReadAllBytes(Path.Combine(destination, ReaderFixture.FilePath))
                .AsSpan().SequenceEqual(ReaderFixture.FileContent)) && repo.Resolve("HEAD") == ObjectId.Parse(fixture.TipId) &&
                repo.Resolve("v1") == ObjectId.Parse(fixture.TagId) &&
                repo.FindRemote("origin")?.FetchUrls.Single() == fixture.DirectoryPath;
            foreach (var (id, _, bytes) in fixture.Objects)
            {
                using var obj = repo.ReadObject(ObjectId.Parse(id));
                using var copy = new MemoryStream();
                obj.Content.CopyTo(copy);
                ok &= bytes.AsSpan().SequenceEqual(copy.ToArray());
            }
            Directory.Delete(destination, recursive: true);
            return ok;
        });
    }
    finally { parent.Delete(recursive: true); }
}

foreach (int version in new[] { 2, 3, 4 })
{
    string label = $"worktree-index-{version}";
    if (!(large || smoke) || !Include(label)) continue;
    using var fixture = Empty();
    var (tip, previous, _) = Generate(fixture).DirectoryTree(smoke ? 12 : 4096, 0);
    var parent = Directory.CreateTempSubdirectory("lokad-index-");
    try
    {
        var source = Repository.Open(fixture.DirectoryPath);
        var repo = Repository.Init(parent.FullName, new() { Format = source.Format });
        repo.SetConfigValues("index", null, "version", [version.ToString()]);
        var packs = Path.Combine("objects", "pack");
        foreach (var file in Directory.EnumerateFiles(Path.Combine(source.GitDirectory, packs)))
            File.Copy(file, Path.Combine(repo.GitDirectory, packs, Path.GetFileName(file)));
        var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
        ObjectId[] targets = [previous, tip];
        var expected = targets.Select(id => source.EnumerateFiles(id).Select(e => new GitIndexEntry(e)).ToArray()).ToArray();
        string index = Path.Combine(repo.GitDirectory, "index");
        int step = 0;
        int Reset()
        {
            int current = step++ % 2;
            repo.MixedReset(targets[current], actor);
            return current;
        }
        bool Check(int current)
        {
            Span<byte> header = stackalloc byte[8];
            using (var file = File.OpenRead(index)) file.ReadExactly(header);
            return System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(header[4..]) == version &&
                repo.Resolve("HEAD") == targets[current] && repo.ReadIndex().SequenceEqual(expected[current]);
        }
        for (int i = 0; i < targets.Length; i++)
        {
            if (!Check(Reset())) throw new InvalidDataException("Incorrect initial index.");
            if (git)
            {
                var listing = GitCli.RunAsync(parent.FullName, "ls-files", "--stage", "-z").GetAwaiter().GetResult();
                var rows = string.Concat(expected[i].Select(e =>
                    $"{Convert.ToString((int)e.File.Mode, 8)} {e.File.Id} 0\t{e.Path}\0"));
                if (!listing.AsSpan().SequenceEqual(System.Text.Encoding.ASCII.GetBytes(rows)))
                    throw new InvalidDataException("Git disagrees with the generated index.");
            }
        }
        Console.WriteLine($"# {label} index_B={new FileInfo(index).Length}");
        Run(label, Reset, Check);
    }
    finally { parent.Delete(recursive: true); }
}

foreach (int size in new[] { 64, 4096 })
{
    string label = $"checkout-{size}";
    if (size > 64 && !(large || smoke) || !Include(label)) continue;
    using var fixture = Empty();
    int width = smoke ? 12 : size;
    var (tip, previous, _) = Generate(fixture).DirectoryTree(width, 0);
    var parent = Directory.CreateTempSubdirectory("lokad-checkout-");
    try
    {
        string destination = Path.Combine(parent.FullName, "work");
        var repo = Repository.Clone(fixture.DirectoryPath, destination);
        var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
        string[] targets = [previous.ToString(), tip.ToString()];
        int step = 0;
        Run(label, () => repo.Checkout(targets[step++ % 2], actor), result =>
        {
            if (result != (step % 2 == 0 ? tip : previous) || repo.Resolve("HEAD") != result) return false;
            for (int i = 0; i < width; i++)
            {
                string path = Path.Combine(destination, $"file{i:D5}.txt");
                bool changed = result == tip;
                if (File.ReadAllText(path) != $"line {(changed && i % 200 == 0 ? i + 1 : i)}\n") return false;
                if (!OperatingSystem.IsWindows() &&
                    File.GetUnixFileMode(path).HasFlag(UnixFileMode.UserExecute) != (changed && i % 200 == 100))
                    return false;
            }
            return true;
        });
    }
    finally { parent.Delete(recursive: true); }
}

foreach (int size in new[] { 64, 4096 })
{
    if (size > 64 && !(large || smoke)) continue;
    bool clean = Include($"status-clean-{size}"), dirty = Include($"status-dirty-{size}");
    bool stage = size == 64 && Include("stage-all"), commit = size == 64 && Include("commit-tracked");
    if (!clean && !dirty && !stage && !commit) continue;
    using var fixture = Empty();
    int width = smoke ? 12 : size;
    var (tip, _, _) = Generate(fixture).DirectoryTree(width, 0);
    var parent = Directory.CreateTempSubdirectory("lokad-author-");
    try
    {
        string destination = Path.Combine(parent.FullName, "work");
        var repo = Repository.Clone(fixture.DirectoryPath, destination);
        var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
        if (clean) Run($"status-clean-{size}", () => repo.Status(), result => result.Count == 0);
        File.WriteAllText(Path.Combine(destination, "file00000.txt"), "edited\n");
        File.Delete(Path.Combine(destination, "file00001.txt"));
        File.WriteAllText(Path.Combine(destination, "new"), "added\n");
        if (dirty) Run($"status-dirty-{size}", () => repo.Status(), result =>
            result.Count == 3 && result[0].Unstaged?.Kind == GitChangeKind.Modified &&
            result[1].Unstaged?.Kind == GitChangeKind.Deleted && result[2].Untracked);
        if (stage)
            Run("stage-all", () => { repo.StageAll(); return repo; }, current =>
            {
                var changes = current.CompareStaged();
                bool ok = changes.Count == 3 && changes[0].Kind == GitChangeKind.Modified &&
                    changes[1].Kind == GitChangeKind.Deleted && changes[2].Kind == GitChangeKind.Added &&
                    current.CompareUnstaged().Count == 0;
                current.MixedReset(tip, actor);
                return ok;
            });
        if (commit)
        {
            var options = new GitCommitOptions { IncludeTracked = true };
            Run("commit-tracked", () => repo.Commit(actor, actor, "edit\n"u8, options), id =>
            {
                bool ok = repo.ReadCommit(id).Parents.Single() == tip &&
                    repo.ReadText(id, new("file00000.txt")) == "edited\n" &&
                    repo.FindEntry(id, new("file00001.txt")) == null && repo.Status() is [{ Untracked: true }];
                repo.MixedReset(tip, actor);
                return ok;
            });
        }
    }
    finally { parent.Delete(recursive: true); }
}

if (Include("checkout-dirty"))
{
    using var fixture = new ReaderFixture(sha256, true);
    var parent = Directory.CreateTempSubdirectory("lokad-dirty-");
    try
    {
        string destination = Path.Combine(parent.FullName, "work");
        var repo = Repository.Clone(fixture.DirectoryPath, destination);
        var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
        var options = new GitCleanOptions { Delete = true, Directories = true, IncludeIgnored = true,
            ExpectedOrigin = fixture.DirectoryPath };
        string tracked = Path.Combine(destination, ReaderFixture.FilePath);
        string build = Path.Combine(destination, "build");
        void Dirty()
        {
            File.WriteAllText(tracked, "dirty");
            Directory.CreateDirectory(build);
            File.WriteAllText(Path.Combine(build, "artifact"), "stale");
            File.WriteAllText(Path.Combine(destination, ".gitignore"), "build/\n");
        }
        Dirty();
        int step = 0;
        Run("checkout-dirty", () =>
        {
            repo.HardReset(repo.Resolve("HEAD"), actor, fixture.DirectoryPath);
            repo.Clean(options);
            return repo.Checkout(step++ % 2 == 0 ? fixture.TaggedCommitId : fixture.TipId, actor);
        }, result =>
        {
            bool tip = step % 2 == 0;
            bool ok = result == ObjectId.Parse(tip ? fixture.TipId : fixture.TaggedCommitId) &&
                repo.Resolve("HEAD") == result && !Directory.Exists(build) &&
                File.ReadAllBytes(tracked).AsSpan().SequenceEqual(tip ? ReaderFixture.FileContent : ReaderFixture.TaggedFileContent);
            Dirty();
            return ok;
        });
    }
    finally { parent.Delete(recursive: true); }
}

foreach (string name in new[] { "fetch-first", "fetch-noop", "fetch-incremental", "fetch-reader" })
{
    if (!Include(name)) continue;
    using var fixture = new FetchWorkload(name, sha256);
    if (name == "fetch-reader") fixture.Readers(samples, smoke);
    else
    {
        Run(name, fixture.Fetch, fixture.Check);
        if (!smoke) Console.WriteLine($"# {name} pack_bytes_including_preflight={fixture.Bytes} calls={samples + 3}");
    }
}

foreach (string name in new[] { "push-first", "push-noop", "push-incremental" })
{
    if (!Include(name)) continue;
    using var fixture = new PushWorkload(name, sha256);
    Run(name, fixture.Push, fixture.Check);
    if (!smoke) Console.WriteLine($"# {name} pack_bytes_including_preflight={fixture.Bytes} calls={samples + 3}");
}

if (large || smoke)
{
    int size = smoke ? 8192 : 8 << 20;
    foreach (string name in new[] { "bulk-clone", "bulk-fetch", "bulk-push" })
    {
        if (!Include(name)) continue;
        using var fixture = Empty();
        using var workload = new BulkWorkload(Generate(fixture), name, size);
        Run(name, workload.Run, workload.Check);
        Console.WriteLine($"# {name} payload_B={size} pack_B={workload.PackBytes}");
    }
    if (Include("bulk-binary"))
    {
        using var fixture = Empty();
        var input = Generate(fixture);
        var old = input.BinaryFile(size);
        var next = input.BinaryFile(size);
        var reader = Repository.Open(fixture.DirectoryPath);
        var expected = new GitChange(GitChangeKind.Modified, old.Entry, next.Entry);
        if (git)
        {
            var stat = GitCli.RunAsync(fixture.DirectoryPath, "diff", "--numstat", old.Tip.ToString(), next.Tip.ToString())
                .GetAwaiter().GetResult();
            if (!stat.AsSpan().SequenceEqual("-\t-\tdata.bin\n"u8)) throw new InvalidDataException("Expected a binary diff.");
        }
        Run("bulk-binary-path", () => reader.Compare(old.Tip, next.Tip).Single(), change => change == expected);
        Run("bulk-binary-patch", () => reader.Diff(old.Tip, next.Tip).Single(),
            patch => patch is { IsBinary: true, Additions: null, Deletions: null, Hunks.Count: 0 } && patch.Change == expected);
    }
}

foreach (string name in new[] { "diff-hunks", "merge-text", "merge-conflict", "rebase-one" })
{
    if (!Include(name)) continue;
    using var fixture = new IntegrationWorkload(name, sha256);
    if (name == "diff-hunks") Run(name, fixture.Diff, stat => stat == new GitDiffStat(1, 0, 2, 2));
    else Run(name, fixture.Integrate, fixture.Check);
}

if (Include("repack"))
{
    ReaderFixture Source()
    {
        var source = new ReaderFixture(sha256, true);
        for (int i = 0; i < 8; i++) source.Commit(source.TipTreeId, source.TipId, 1700000500 + i, $"additional {i}\n");
        return source;
    }

    var fixture = Source();
    try
    {
        var repo = Repository.Open(fixture.DirectoryPath);
        Run("repack", () => repo.Repack(), result =>
        {
            bool ok = result.PackedObjects == fixture.Objects.Count && result.PrunedObjects == 0 &&
                result.RetiredPacks == 1 && Directory.GetFiles(Path.Combine(fixture.DirectoryPath, "objects/pack"), "*.idx").Length == 1;
            foreach (var (hex, _, _) in fixture.Objects) repo.ReadObject(ObjectId.Parse(hex)).Dispose();
            fixture.Dispose();
            fixture = Source();
            repo = Repository.Open(fixture.DirectoryPath);
            return ok;
        });
    }
    finally { fixture.Dispose(); }
}

if (Include("write-refs"))
{
    using var fixture = new ReaderFixture(sha256, true);
    var reader = Repository.Open(fixture.DirectoryPath);
    reader.SetConfigValues("core", null, "logallrefupdates", ["true"]);
    var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    var tip = new GitReferenceValue(ObjectId.Parse(fixture.TipId));
    var prior = new GitReferenceValue(ObjectId.Parse(fixture.TaggedCommitId));
    const string main = "refs/heads/main", remote = "refs/remotes/origin/main";
    reader.UpdateReferences([new(remote, null, tip)], actor, "initialize");
    GitReferenceUpdate[] back = [new(main, tip, prior), new(remote, tip, prior)];
    GitReferenceUpdate[] forward = [new(main, prior, tip), new(remote, prior, tip)];
    int step = 0;
    Run("write-refs", () =>
    {
        var updates = step++ % 2 == 0 ? back : forward;
        reader.UpdateReferences(updates, actor, "advance");
        return updates[0].Value;
    }, expected => reader.FindReference(main)?.Value == expected && reader.FindReference(remote)?.Value == expected &&
        reader.FindReference("HEAD")?.Id == expected?.Id);
}

if (Include("write-remote"))
{
    using var fixture = Empty();
    var reader = Repository.Open(fixture.DirectoryPath);
    string[][] urls = [["file:///one", "alias:backup"], ["file:///two", "alias:backup"]];
    reader.AddRemote("origin", "file:///initial");
    int step = 0;
    Run("write-remote", () =>
    {
        var next = urls[step++ % 2];
        reader.SetRemoteUrls("origin", next);
        return next;
    }, expected => Repository.Open(fixture.DirectoryPath).FindRemote("origin")!.StoredUrls.SequenceEqual(expected));
}

if (Include("release-replay"))
{
    using var fixture = Empty();
    var source = Generate(fixture);
    int updates = smoke ? 2 : 8;
    var revisions = source.Releases(smoke ? 100 : 10000, updates);
    var replay = new Workloads.Replay(source, revisions);
    for (int i = 0; i < updates; i++)
    {
        replay.Publish(i);
        replay.Check(i, replay.Read(), git);
        replay.Check(i, replay.Read());
    }
    Console.WriteLine("# verified release-replay");
    replay.Reset();
    const int interval = 8;
    Measure("release-replay", replay.Read, (i, report) => replay.Check(i / interval, report),
        i => { if (i % interval == 0) replay.Publish(i / interval); }, updates * interval);
}

foreach (var mode in Enum.GetValues<GitRenameDetection>())
{
    string label = $"moves-{mode.ToString().ToLowerInvariant()}";
    if (!Include(label)) continue;
    using var fixture = Empty();
    var moves = Generate(fixture).Moves(smoke ? 8 : 128);
    var reader = Repository.Open(fixture.DirectoryPath);
    var options = new GitCompareOptions { Renames = mode };
    Run(label, () => reader.Compare(moves.Before, moves.After, options).ToArray(),
        actual => moves.Matches(mode, actual));
}

if ((large || smoke) && Include("moves-limit"))
{
    const GitRenameDetection mode = GitRenameDetection.Similarity;
    var options = smoke ? new GitCompareOptions { Renames = mode, MaxCandidatePairs = 16 }
                        : new GitCompareOptions { Renames = mode };
    foreach (int count in smoke ? new[] { 8, 12 } : new[] { 632, 636 })
    {
        using var fixture = Empty();
        var moves = Generate(fixture).Moves(count);
        var reader = Repository.Open(fixture.DirectoryPath);
        int pairs = count / 2 * (count / 2);
        bool Rejects(GitCompareOptions limits, string expected)
        {
            try
            {
                using var changes = reader.Compare(moves.Before, moves.After, limits).GetEnumerator();
                changes.MoveNext();
                return false;
            }
            catch (GitRenameLimitException ex) when (ex.Limit == expected) { return true; }
        }
        // After exact matching the remaining source and target IDs are all
        // distinct. Check both resource counts independently of timing.
        var exact = new GitCompareOptions { Renames = mode, MaxCandidatePairs = pairs, MaxBlobReads = count };
        var tooFew = new GitCompareOptions { Renames = mode, MaxCandidatePairs = pairs, MaxBlobReads = count - 1 };
        if (!moves.Matches(mode, reader.Compare(moves.Before, moves.After, exact).ToArray()) ||
            !Rejects(tooFew, nameof(options.MaxBlobReads)))
            throw new InvalidDataException("Incorrect rename scoring budget.");
        if (pairs > options.MaxCandidatePairs)
            Run("moves-limit-rejected", () => Rejects(options, nameof(options.MaxCandidatePairs)), ok => ok);
        else
            Run("moves-limit-scored", () => reader.Compare(moves.Before, moves.After, options).ToArray(),
                changes => moves.Matches(mode, changes));
    }
}

var binaryChain = BlobCase.Cases.Single(b => b.Name == "mixed50binary");
foreach (var blob in BlobCase.Cases.Where(b => b.Depth == 50 || b is { Depth: > 0, Size: > 1048576 })
    .Append(binaryChain with { Name = "mixed50middle", EditAt = smoke ? 2048 : binaryChain.Size / 2 })
    .Append(binaryChain with { Name = "mixed50last", EditAt = ^1 }))
{
    string label = "delta-" + blob.Name;
    bool warm = Include(label);
    bool stages = (large || smoke) && Include("delta-stages-" + blob.Name);
    if (!warm && !stages) continue;
    using var fixture = Empty();
    var input = smoke ? blob with { Size = blob.Size > 1048576 ? 1048577 : 4096, Depth = 4 } : blob;
    var (id, expected) = input.Prepare(fixture, sha256, seed);
    var reader = Repository.Open(fixture.DirectoryPath);
    byte[] buffer = new byte[expected.Length];
    (long Length, bool Spilled) Read()
    {
        using var obj = reader.ReadObject(id);
        obj.Content.ReadExactly(buffer);
        return (obj.Length, obj.Content is FileStream);
    }
    bool Valid((long Length, bool Spilled) value) => value.Length == expected.Length &&
        value.Spilled == (expected.Length > 1048576) && expected.AsSpan().SequenceEqual(buffer);
    if (warm) Run(label, Read, Valid);
    if (stages)
    foreach (bool second in new[] { false, true })
    {
        string name = label + (second ? "-second" : "-first");
        void Check(int _, (long Length, bool Spilled) value)
        {
            if (!Valid(value)) throw new InvalidDataException($"Incorrect result for {name}.");
        }
        void Prepare(int i)
        {
            reader = Repository.Open(fixture.DirectoryPath);
            if (second) Check(i, Read());
        }
        for (int i = 0; i < 3; i++)
        {
            Prepare(i);
            Check(i, Read());
        }
        Console.WriteLine($"# verified {name}");
        Measure(name, Read, Check, Prepare);
    }
}

foreach (int boundary in new[] { 47, 8192, 16384, 65536, 1048576 })
foreach (int size in new[] { boundary - 1, boundary, boundary + 1 })
{
    string label = $"payload-{size}";
    if (!Include(label)) continue;
    using var fixture = Empty();
    var (id, expected) = new BlobCase(label, size, Entropy: true).Prepare(fixture, sha256, seed);
    var reader = Repository.Open(fixture.DirectoryPath);
    byte[] buffer = new byte[size];
    Run(label, () =>
    {
        using var obj = reader.ReadObject(id);
        obj.Content.ReadExactly(buffer);
        return (obj.Length, Spilled: obj.Content is FileStream);
    }, value => value.Length == size && value.Spilled == (size > 1048576) &&
        expected.AsSpan().SequenceEqual(buffer));
}

foreach (int boundary in new[] { 16384, 65536 })
foreach (int size in new[] { boundary - 1, boundary, boundary + 1 })
{
    bool pack = boundary == 65536;
    string label = $"{(pack ? "pack" : "compressed")}-{size}";
    if (!Include(label)) continue;
    using var fixture = Empty();
    var (id, expected) = StorageTransitions.Prepare(fixture, sha256, seed, size, pack);
    var bytes = new byte[expected.Length];
    Run(label, () =>
    {
        using var stream = Repository.Open(fixture.DirectoryPath).OpenBlob(id);
        stream.ReadExactly(bytes);
        return stream.Length;
    }, n => n == bytes.Length && bytes.AsSpan().SequenceEqual(expected));
}

foreach (int size in new[] { 65535, 65536, 65537, 2 << 20 })
{
    string label = $"seek-{size}";
    if (!Include(label)) continue;
    using var fixture = Empty();
    var (id, expected) = new BlobCase(label, size, Entropy: true).Prepare(fixture, sha256, seed);
    var reader = Repository.Open(fixture.DirectoryPath);
    byte[] buffer = new byte[128];
    Run(label, () =>
    {
        using var stream = reader.OpenBlob(id);
        stream.ReadExactly(buffer.AsSpan(0, 64));
        stream.Seek(-64, SeekOrigin.End);
        stream.ReadExactly(buffer.AsSpan(64));
        return stream.Length;
    }, n => n == size && buffer.AsSpan(0, 64).SequenceEqual(expected.AsSpan(0, 64)) &&
        buffer.AsSpan(64).SequenceEqual(expected.AsSpan(size - 64)));
}

foreach (var layout in new[] { "bare", "nested", "gitfile", "linked" })
{
    string label = $"open-{layout}";
    if (!Include(label)) continue;
    using var fixture = Empty();
    var (path, common) = Layout(fixture.DirectoryPath, layout);
    Run(label, () => Repository.Open(path), repo => repo.CommonDirectory == common &&
        repo.IsBare == (layout == "bare") && repo.Format == (sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1));
}

foreach (int count in new[] { 10, 1000 })
{
    string label = $"tags-{count}";
    if (!Include(label)) continue;
    using var fixture = Empty();
    int n = smoke ? Math.Min(count, 20) : count;
    var ids = Generate(fixture).Tags(smoke ? 100 : 10000, n);
    var reader = Repository.Open(fixture.DirectoryPath);
    var expected = Enumerable.Range(0, n).Select(i => $"refs/tags/release/{i:D5}").ToArray();
    if (reader.ResolveCommit("latest") != ids[^1] || reader.DescribeTag(ids[^1]) != "latest" ||
        reader.EnumerateTags().Count() != n + 3 || reader.EnumerateTags(mergedInto: ids[^1]).Count() != n + 2)
        throw new InvalidDataException("Tag oracle failed.");
    Run(label + "-describe", () => reader.DescribeTag(ids[^1]), value => value == "latest");
    Run(label + "-merged", () => reader.EnumerateTags(["release/*"], ids[^1]).Select(t => t.Name).ToArray(),
        names => names.SequenceEqual(expected));
}

foreach (bool annotated in new[] { false, true })
{
    string group = annotated ? "tags-annotated" : "tags-competing";
    if (!Include(group)) continue;
    foreach (bool skew in new[] { false, true })
    {
        using var fixture = Empty();
        var tip = Generate(fixture).CompetingTags(smoke ? 16 : 1000, skew, annotated);
        string expected = skew ? "short" : "long";
        if (annotated) expected += "-b";
        if (git)
        {
            var name = GitCli.RunAsync(fixture.DirectoryPath, "describe", "--tags", "--abbrev=0", tip.ToString())
                .GetAwaiter().GetResult();
            if (System.Text.Encoding.ASCII.GetString(name).TrimEnd() != expected)
                throw new InvalidDataException("Git chose a different competing tag.");
        }
        string label = group + (skew ? "-skew" : "-ordered");
        var reader = Repository.Open(fixture.DirectoryPath);
        Run(label + "-fresh", () => Repository.Open(fixture.DirectoryPath).DescribeTag(tip), name => name == expected);
        Run(label + "-warm", () => reader.DescribeTag(tip), name => name == expected);
    }
}

if (Include("refs-prefix"))
{
    using var fixture = Empty();
    var objects = Enumerable.Range(0, 2048).Select(i =>
        PackFixture.Blob(System.Text.Encoding.ASCII.GetBytes($"blob {i}"), sha256)).ToArray();
    PackFixture.Write(Path.Combine(fixture.DirectoryPath, "objects", "pack"), sha256, objects);
    var groups = objects.GroupBy(o => o.Id[..4]).ToArray();
    string ambiguous = groups.First(g => g.Count() > 1).Key;
    var unique = groups.First(g => g.Count() == 1).Single();
    var expected = ObjectId.Parse(unique.Id);
    var reader = Repository.Open(fixture.DirectoryPath);
    string prefix = unique.Id[..4];
    Run("refs-prefix-unique", () => reader.Resolve(prefix), id => id == expected);
    Run("refs-prefix-ambiguous", () =>
    {
        try { reader.Resolve(ambiguous); }
        catch (AmbiguousRevisionException) { return true; }
        return false;
    }, rejected => rejected);
}

foreach (int count in new[] { 10, 10000 })
foreach (var storage in Enum.GetValues<GitReferenceStorage>())
{
    string label = $"ref-storage-{storage.ToString().ToLowerInvariant()}-{count}";
    if (!Include(label)) continue;
    using var fixture = new ReferenceWorkload(storage, smoke ? Math.Min(count, 100) : count, sha256);
    Run(label + "-open", fixture.Open, fixture.Check);
    Run(label + "-stable", fixture.Lookup, fixture.Check);
    Run(label + "-enumerate", fixture.Enumerate, fixture.CheckAll);
    Run(label + "-update", fixture.Publish, fixture.CheckBatch);

    void Check(int _, GitReference? reference)
    {
        if (!fixture.Check(reference)) throw new InvalidDataException("Stale ref after batch update.");
    }
    for (int i = 0; i < 3; i++)
    {
        fixture.Publish();
        Check(i, fixture.Lookup());
    }
    Console.WriteLine($"# verified {label}-changed");
    Measure(label + "-changed", fixture.Lookup, Check, _ => fixture.Publish());
}

foreach (int count in new[] { 10, 10000 })
{
    string label = $"refs-live-{count}";
    if (!Include(label)) continue;
    using var fixture = new ReaderFixture(sha256, true);
    int n = smoke ? Math.Min(count, 100) : count;
    var path = Path.Combine(fixture.DirectoryPath, "packed-refs");
    var stamp = File.GetLastWriteTimeUtc(path);
    string suffix = " refs/heads/main\n" + string.Concat(Enumerable.Range(1, n - 1)
        .Select(i => $"{fixture.TipId} refs/remotes/origin/feature{i:D6}\n"));
    var versions = new[] { fixture.FirstCommitId, fixture.TaggedCommitId }.Select(ObjectId.Parse).ToArray();
    var contents = versions.Select(id => System.Text.Encoding.ASCII.GetBytes(id + suffix)).ToArray();
    void Publish(int i)
    {
        File.WriteAllBytes(path + ".lock", contents[i % 2]);
        File.SetLastWriteTimeUtc(path + ".lock", stamp);
        File.Move(path + ".lock", path, true);
    }
    Publish(0);
    var reader = Repository.Open(fixture.DirectoryPath);
    ObjectId? Read() => reader.FindReference("main")?.Id;
    Run(label + "-stable", Read, value => value == versions[0]);
    void Check(int i, ObjectId? value)
    {
        if (value != versions[i % 2]) throw new InvalidDataException("Stale packed ref.");
    }
    for (int i = 1; i <= 3; i++)
    {
        Publish(i);
        Check(i, Read());
    }
    Console.WriteLine($"# verified {label}-changed");
    Measure(label + "-changed", Read, Check, Publish);
}

foreach (bool sorted in new[] { false, true })
{
    string scenario = sorted ? "refs-endpoints-sorted" : "refs-endpoints";
    if (!Include(scenario)) continue;
    using var fixture = new ReaderFixture(sha256, true);
    int count = smoke ? 100 : 10_000;
    string path = Path.Combine(fixture.DirectoryPath, "packed-refs");
    DateTime stamp = File.GetLastWriteTimeUtc(path);
    var versions = new[] { fixture.FirstCommitId, fixture.TipId }.Select(ObjectId.Parse).ToArray();
    var from = ObjectId.Parse(fixture.TaggedCommitId);
    string suffix = " refs/heads/main\n" + string.Concat(Enumerable.Range(1, count - 2)
        .Select(i => $"{fixture.TipId} refs/remotes/origin/feature{i:D6}\n")) + $"{fixture.TagId} refs/tags/v1\n";
    string header = sorted ? "# pack-refs with: sorted \n" : "";
    var tables = versions.Select(id => System.Text.Encoding.ASCII.GetBytes(header + id + suffix)).ToArray();
    void Publish(int i)
    {
        File.WriteAllBytes(path + ".lock", tables[i % 2]);
        File.SetLastWriteTimeUtc(path + ".lock", stamp);
        File.Move(path + ".lock", path, true);
    }

    foreach (bool full in new[] { false, true })
    foreach (bool pair in new[] { false, true })
    {
        string tag = full ? "refs/tags/v1" : "v1", branch = full ? "refs/heads/main" : "main";
        string label = $"{scenario}-{(full ? "full" : "short")}-{(pair ? "pair" : "independent")}";
        Publish(0);
        var reader = Repository.Open(fixture.DirectoryPath);
        (GitCommit From, GitCommit To) Read() => pair
            ? reader.ReadCommitPair(tag, branch)
            : (reader.ReadCommit(reader.ResolveCommit(tag)), reader.ReadCommit(reader.ResolveCommit(branch)));
        bool Valid(int i, (GitCommit From, GitCommit To) result) =>
            result.From.Id == from && result.To.Id == versions[i % 2];
        void Check(int i, (GitCommit From, GitCommit To) result)
        {
            if (!Valid(i, result)) throw new InvalidDataException("Stale endpoint.");
        }
        Run(label + "-stable", Read, value => Valid(0, value));
        for (int i = 1; i <= 3; i++)
        {
            Publish(i);
            Check(i, Read());
        }
        Console.WriteLine($"# verified {label}-changed");
        Measure(label + "-changed", Read, Check, Publish);
    }
}

foreach (int count in new[] { 1, 8, 32 })
{
    string label = $"refs-resident-{count}";
    if (!(large || smoke) || !Include(label)) continue;
    using var readers = new ResidentReferences(count);
    readers.Prepare(label, sha256, smoke);
    Run(label, readers.Read, readers.Check);
}

if ((large || smoke) && Include("refs-100000"))
{
    using var fixture = new ReaderFixture(sha256, true);
    int n = smoke ? 100 : 100000;
    var path = Path.Combine(fixture.DirectoryPath, "packed-refs");
    using (var file = File.CreateText(path))
    {
        file.NewLine = "\n";
        file.WriteLine("# pack-refs with: sorted ");
        file.WriteLine($"{fixture.TipId} refs/heads/main");
        for (int i = 0; i < n - 2; i++)
            file.WriteLine($"{fixture.TaggedCommitId} refs/remotes/origin/feature{i:D6}");
        file.WriteLine($"{fixture.TagId} refs/tags/v1");
    }
    File.WriteAllText(Path.Combine(fixture.DirectoryPath, "refs", "heads", "main"), fixture.FirstCommitId + "\n");
    var reader = Repository.Open(fixture.DirectoryPath);
    var expected = ObjectId.Parse(fixture.TaggedCommitId);
    if (reader.ResolveCommit("HEAD") != ObjectId.Parse(fixture.FirstCommitId) ||
        reader.ResolveCommit("v1") != expected || reader.ResolveCommit(fixture.TaggedCommitId[..10]) != expected)
        throw new InvalidDataException("Reference oracle failed.");
    string remote = $"origin/feature{n - 3:D6}";
    Run("refs-100000-remote", () => reader.ResolveCommit(remote), id => id == expected);
    Run("refs-100000-enumerate", () => reader.EnumerateReferences().Count(), actual => actual == n);
}

if ((large || smoke) && Include("capacity"))
{
    using var fixture = Empty();
    var workload = new IndexCapacity(fixture, sha256, smoke);
    workload.Populate(false);
    Run("capacity-fit", workload.Read, workload.Check);
    workload.Populate(true);
    Run("capacity-overflow", workload.Read, workload.Check);
    workload.InterleaveFrequentReads();
    Run("capacity-mixed", workload.Read, workload.Check);
}

foreach (int count in new[] { 65534, 65535, 65536 })
{
    string label = $"index-{count}";
    if (!(large || smoke) || !Include(label)) continue;
    using var fixture = Empty();
    int n = smoke ? 128 + count - 65534 : count;
    var random = new Random(seed);
    var rows = Enumerable.Range(0, n).Select(_ =>
    {
        var content = new byte[32];
        random.NextBytes(content);
        return PackFixture.Blob(content, sha256);
    }).ToArray();
    PackFixture.Write(Path.Combine(fixture.DirectoryPath, "objects", "pack"), sha256, rows);
    var id = ObjectId.Parse(rows[^1].Id);
    byte[] buffer = new byte[32];
    Run(label, () =>
    {
        using var obj = Repository.Open(fixture.DirectoryPath).ReadObject(id);
        obj.Content.ReadExactly(buffer);
        return obj.Length;
    }, length => length == buffer.Length && buffer.AsSpan().SequenceEqual(rows[^1].Data));
}

if (Include("history-shapes"))
{
    using var fixture = Empty();
    var g = Generate(fixture).CrossingHistory(smoke ? 16 : 2048);
    Repository Open() => Repository.Open(fixture.DirectoryPath);
    if (git)
    {
        ObjectId[] Git(params string[] args) =>
            System.Text.Encoding.ASCII.GetString(GitCli.RunAsync(fixture.DirectoryPath, args).GetAwaiter().GetResult())
                .Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(ObjectId.Parse).ToArray();
        if (!Git("merge-base", "--all", g.Left.ToString(), g.Right.ToString()).ToHashSet().SetEquals([g.A, g.B]) ||
            !Git("rev-list", $"{g.Left}...{g.Right}").SequenceEqual([g.Left, g.Right]) ||
            !Git("rev-list", g.Left.ToString()).SequenceEqual([g.Left, g.A, .. g.Stem.Reverse(), g.B]) ||
            !Git("rev-list", "--date-order", g.Left.ToString()).SequenceEqual([g.Left, g.A, g.B, .. g.Stem.Reverse()]))
            throw new InvalidDataException("Git disagrees with the generated merge or skewed history.");
    }
    Run("history-ancestor-yes", () => Open().IsAncestor(g.Stem[0], g.Left), yes => yes);
    Run("history-ancestor-no", () => Open().IsAncestor(g.Isolated, g.Left), yes => !yes);
    Run("history-cross-bases", () => Open().MergeBases(g.Left, g.Right), ids => ids.SequenceEqual([g.A, g.B]));
    Run("history-cross-symmetric", () => Open().WalkRange(g.Left, g.Right, symmetric: true).Select(c => c.Id).ToArray(),
        ids => ids.SequenceEqual([g.Left, g.Right]));
    Run("history-skew-first", () => Open().WalkHistory(g.Left).First().Id, id => id == g.Left);
    Run("history-skew-time", () => Open().WalkHistory(g.Left).Select(c => c.Id).ToArray(),
        ids => ids.SequenceEqual([g.Left, g.A, .. g.Stem.Reverse(), g.B]));
    Run("history-skew-topological", () => Open().WalkHistory(g.Left, GitHistoryOrder.Topological).Select(c => c.Id).ToArray(),
        ids => ids.SequenceEqual([g.Left, g.A, g.B, .. g.Stem.Reverse()]));
    int cut = g.Stem.Length / 2;
    File.WriteAllText(Path.Combine(fixture.DirectoryPath, "shallow"), g.Stem[cut] + "\n");
    Run("history-shallow", () =>
    {
        var visible = new List<ObjectId>();
        try { foreach (var commit in Open().WalkHistory(g.Left)) visible.Add(commit.Id); }
        catch (ShallowHistoryException error) { return (visible, error.Id); }
        throw new InvalidDataException("Shallow walk did not report the boundary.");
    }, r => r.Id == g.Stem[cut] && r.visible.SequenceEqual([g.Left, g.A, .. g.Stem.Skip(cut).Reverse(), g.B]));
}

if (Include("shared-subtree"))
{
    using var fixture = Empty();
    var (tips, first, last) = Generate(fixture).SharedSubtree(smoke ? 32 : 4096, smoke ? 4 : 128);
    Run("subtree-first", () => Repository.Open(fixture.DirectoryPath).EnumerateFiles(tips[^1]).First(), e => e == first);
    Run("subtree-rotating", () =>
    {
        var repo = Repository.Open(fixture.DirectoryPath);
        return tips.Select(id => repo.FindEntry(id, last.Path)).ToArray();
    }, entries => entries.Length == tips.Length && entries.All(e => e == last));
}

foreach (int roots in new[] { 128, 2048, 2049, 4096 })
{
    string label = $"subtree-resident-{roots}";
    if (!(large || smoke) || !Include(label)) continue;
    using var fixture = Empty();
    var (tips, _, last) = Generate(fixture).SharedSubtree(smoke ? 32 : 4096, smoke ? 4 : roots);
    var output = new GitTreeEntry?[tips.Length];
    var reader = Repository.Open(fixture.DirectoryPath);
    GitTreeEntry?[] Read()
    {
        for (int i = 0; i < tips.Length; i++) output[i] = reader.FindEntry(tips[i], last.Path);
        return output;
    }
    bool Check(GitTreeEntry?[] entries) => entries.All(entry => entry == last);

    // Load the pack index before measuring the additional memory retained
    // by parsed commits, directories and paths. Keep one reader across passes.
    using (reader.ReadObject(tips[0])) { }
    if (!smoke)
    {
        long baseline = GC.GetTotalMemory(forceFullCollection: true);
        if (!Check(Read())) throw new InvalidDataException("Incorrect shared path.");
        long retained = GC.GetTotalMemory(forceFullCollection: true) - baseline;
        Console.WriteLine($"# {label} retained_B={retained}");
    }
    Run(label, Read, Check);
}

if ((large || smoke) && Include("subtree-access"))
{
    using var fixture = Empty();
    // Each short path costs 512 B of the 1 MiB budget.
    int capacity = smoke ? 8 : 2048;
    var (tips, _, last) = Generate(fixture).SharedSubtree(smoke ? 32 : 4096, 2 * capacity);
    var access = new PathAccess(capacity, seed);
    foreach (var (name, passes) in access.Orders())
    {
        string label = "subtree-access-" + name;
        var reader = Repository.Open(fixture.DirectoryPath);
        var output = new GitTreeEntry?[passes[0].Length];
        int step = 0;
        Run(label, () =>
        {
            var order = passes[step++ % passes.Length];
            for (int i = 0; i < order.Length; i++) output[i] = reader.FindEntry(tips[order[i]], last.Path);
            return output;
        }, entries => entries.All(entry => entry == last));
        if (!smoke) access.Report(label, passes, samples);
    }
}

if ((large || smoke) && Include("raw-passes"))
{
    foreach (int total in smoke ? new[] { 16 } : new[] { 64, 1024 })
    {
        using var fixture = Empty();
        var rows = Generate(fixture).StorageSeries(8, total * 8);
        var expected = rows.SelectMany(r => r.Payload).ToArray();
        var bytes = new byte[expected.Length];
        var reader = Repository.Open(fixture.DirectoryPath);
        byte[] Read()
        {
            for (int i = 0; i < rows.Length; i++)
            {
                using var obj = reader.ReadObject(rows[i].Id);
                if (obj.Kind != GitObjectKind.Blob || obj.Length != rows[i].Payload.Length)
                    throw new InvalidDataException("Incorrect packed blob.");
                obj.Content.ReadExactly(bytes.AsSpan(i * 2048, 2048));
            }
            return bytes;
        }
        bool Valid(byte[] data) => data.AsSpan().SequenceEqual(expected);
        string label = $"raw-passes-{total}";
        foreach (bool second in new[] { false, true })
        {
            void Check(int _, byte[] data)
            {
                if (!Valid(data)) throw new InvalidDataException("Incorrect packed bytes.");
            }
            void Prepare(int i)
            {
                reader = Repository.Open(fixture.DirectoryPath);
                if (second) Check(i, Read());
            }
            for (int i = 0; i < 3; i++)
            {
                Prepare(i);
                Check(i, Read());
            }
            string name = label + (second ? "-second" : "-first");
            Console.WriteLine($"# verified {name}");
            Measure(name, Read, Check, Prepare);
        }
        Run(label + "-repeated", Read, Valid);
    }
}

if (git && Include("multi-pack-index"))
{
    using var fixture = Empty();
    int packs = smoke ? 8 : 256;
    var rows = Generate(fixture).StorageSeries(packs, packs * 8);
    string root = fixture.DirectoryPath;
    var extra = PackFixture.Blob("published after the multi-pack-index"u8.ToArray(), sha256);
    var missing = ObjectId.Parse(extra.Id);
    var reader = Repository.Open(root);
    Query("plain", false);
    GitCli.RunAsync(root, "multi-pack-index", "write").GetAwaiter().GetResult();
    GitCli.RunAsync(root, "multi-pack-index", "verify").GetAwaiter().GetResult();
    Query("indexed", false);
    PackFixture.Write(Path.Combine(root, "objects", "pack"), sha256, [extra]);
    Query("stale", true);

    void Query(string layout, bool published)
    {
        string prefix = "multi-pack-index-" + layout;
        using var oracle = new MemoryStream();
        foreach (var row in rows) Append(row.Id, row.Payload);
        if (published) Append(missing, extra.Data);
        else oracle.Write(System.Text.Encoding.ASCII.GetBytes($"{missing} missing\n"));
        void Append(ObjectId id, byte[] payload)
        {
            oracle.Write(System.Text.Encoding.ASCII.GetBytes($"{id} blob {payload.Length}\n"));
            oracle.Write(payload);
            oracle.WriteByte(10);
        }
        var commands = System.Text.Encoding.ASCII.GetBytes(string.Concat(rows.Select(r => r.Id + "\n")) + missing + "\n");
        var expected = oracle.ToArray();
        Run(prefix + "-git", () => GitCli.RunWithInputAsync(root, commands, "cat-file", "--batch")
            .GetAwaiter().GetResult(), bytes => bytes.AsSpan().SequenceEqual(expected));
        var buffer = new byte[rows.Length * 2048];
        Run(prefix + "-managed", () =>
        {
            for (int i = 0; i < rows.Length; i++)
            {
                using var obj = reader.ReadObject(rows[i].Id);
                if (obj.Length != 2048 || obj.Kind != GitObjectKind.Blob)
                    throw new InvalidDataException("Incorrect packed blob.");
                obj.Content.ReadExactly(buffer.AsSpan(i * 2048, 2048));
            }
            return buffer;
        }, data =>
        {
            for (int i = 0; i < rows.Length; i++)
                if (!rows[i].Payload.AsSpan().SequenceEqual(data.AsSpan(i * 2048, 2048))) return false;
            return true;
        });
        var tail = new byte[extra.Data.Length];
        Run(prefix + "-last", () =>
        {
            try
            {
                using var obj = reader.ReadObject(missing);
                obj.Content.ReadExactly(tail);
                return obj.Length;
            }
            catch (GitObjectNotFoundException e) when (e.Id == missing) { return -1L; }
        }, n => published ? n == tail.Length && tail.AsSpan().SequenceEqual(extra.Data) : n == -1);
    }
}

void FreshRange(string root, string label, ObjectId[] ids, int take, bool timeGit)
{
    var left = ids[^(take + 1)];
    var expected = ids.TakeLast(take).Reverse().ToArray();
    var output = System.Text.Encoding.ASCII.GetBytes(string.Join("\n", expected.AsEnumerable()) + "\n");
    byte[] GitRange() => GitCli.RunAsync(root, "-c", "core.commitGraph=true", "rev-list",
        $"{left}..{ids[^1]}").GetAwaiter().GetResult();
    if (timeGit) Run(label + "-git", GitRange, bytes => bytes.AsSpan().SequenceEqual(output));
    else if (git && !GitRange().AsSpan().SequenceEqual(output))
        throw new InvalidDataException("Unexpected Git range.");

    var buffer = new ObjectId[take];
    Run(timeGit ? label + "-managed" : label, () =>
    {
        int n = 0;
        foreach (var commit in Repository.Open(root).WalkRange(left, ids[^1]))
            buffer[n++] = commit.Id;
        return n;
    }, n => n == buffer.Length && buffer.SequenceEqual(expected));
}

// Keep the answer fixed while increasing the excluded ancestry. Each
// commit adds three objects. The middle two cases cross 65,535 objects.
foreach (int depth in Workloads.RangeDepths)
{
    string label = $"range-depth-{depth}";
    if (!(large || smoke) || !Include(label)) continue;
    using var fixture = Empty();
    int count = smoke ? 100 + 10 * (depth / 10000) : depth;
    var ids = Generate(fixture).Graph(count, merges: true);
    FreshRange(fixture.DirectoryPath, label, ids, smoke ? 10 : 100, timeGit: false);
}

foreach (string layout in Workloads.RangeLayouts)
{
    string label = "range-order-" + layout;
    if (!(large || smoke) || !Include(label)) continue;
    using var fixture = Empty();
    var ids = Generate(fixture).RangeByLayout(smoke ? 300 : 10000, layout);
    FreshRange(fixture.DirectoryPath, label, ids, 100, timeGit: false);
}

foreach (string layout in RangePacks.Layouts)
{
    string label = "range-repack-" + layout;
    if (!git || !Include(label)) continue;
    using var fixture = Empty();
    string? source = smoke ? null : Environment.GetEnvironmentVariable("LOKAD_GIT_RANGE_PACKS");
    var ids = RangePacks.Prepare(Generate(fixture), sha256, layout, smoke, source);
    FreshRange(fixture.DirectoryPath, label, ids, smoke ? 10 : 100, timeGit: false);
}

if (git && Include("range-repeat"))
{
    using var fixture = Empty();
    string root = fixture.DirectoryPath;
    var ids = RangePacks.Prepare(Generate(fixture), sha256, "standard", smoke, null);
    int take = smoke ? 10 : 100;
    FreshRange(root, "range-repeat-fresh", ids, take, timeGit: false);
    var left = ids[^(take + 1)];
    // The tip merges two siblings. Its second parent excludes both the
    // merge and the first parent while retaining the rest of the range.
    var full = ids.TakeLast(take).Reverse().ToArray();
    var expected = new[] { full, full[2..] };
    var shorter = GitCli.RunAsync(root, "rev-list", $"{left}..{ids[^3]}").GetAwaiter().GetResult();
    if (!System.Text.Encoding.ASCII.GetString(shorter).Split('\n', StringSplitOptions.RemoveEmptyEntries)
        .Select(ObjectId.Parse).SequenceEqual(expected[1]))
        throw new InvalidDataException("Unexpected shorter range from Git.");
    var reader = Repository.Open(root);
    var output = new ObjectId[take];
    int Read(int variant)
    {
        int n = 0;
        foreach (var commit in reader.WalkRange(left, expected[variant][0])) output[n++] = commit.Id;
        return n;
    }
    bool Check(int count, int variant) => output.AsSpan(0, count).SequenceEqual(expected[variant]);
    Run("range-repeat-identical", () => Read(0), n => Check(n, 0));
    int step = 0;
    Run("range-repeat-moving", () => Read(++step % 2), n => Check(n, step % 2));
}

if (git && Include("commit-graph"))
{
    using var fixture = Empty();
    var generator = Generate(fixture);
    string root = fixture.DirectoryPath;
    int total = smoke ? 100 : 10000, take = smoke ? 10 : 100;
    var first = generator.Graph(total - 2 * take, merges: true);
    byte[] Git(params string[] arguments) => GitCli.RunAsync(root, arguments).GetAwaiter().GetResult();
    Git("commit-graph", "write", "--reachable", "--split=no-merge");
    var ids = generator.ExtendGraph(first, total, merges: true);
    string info = Path.Combine(root, "objects", "info");
    var chain = Path.Combine(info, "commit-graphs");
    var hidden = Path.Combine(root, "held");
    void Query(string layout, int layers)
    {
        if (layers > 0 && File.ReadAllLines(Path.Combine(chain, "commit-graph-chain")).Length != layers)
            throw new InvalidDataException("Unexpected split graph layer count.");
        if (layout != "plain") Git("commit-graph", "verify");
        FreshRange(root, $"commit-graph-{layout}-short", ids, take, timeGit: true);
        FreshRange(root, $"commit-graph-{layout}-long", ids, total / 2, timeGit: true);
    }
    Directory.Move(chain, hidden);
    Query("plain", 0);
    Directory.Move(hidden, chain);
    Query("stale", 1);
    Git("commit-graph", "write", "--reachable", "--split=no-merge");
    Query("split", 2);
    Git("commit-graph", "write", "--reachable");
    if (!File.Exists(Path.Combine(info, "commit-graph"))) throw new InvalidDataException("Missing graph.");
    Query("single", 0);
}

if (large && Include("graph-100000"))
{
    using var fixture = Empty();
    var ids = Generate(fixture).Graph(100000, merges: true);
    var buffer = new ObjectId[ids.Length];
    Run("graph-100000", () =>
    {
        int n = 0;
        foreach (var commit in Repository.Open(fixture.DirectoryPath).WalkHistory(ids[^1]))
            buffer[n++] = commit.Id;
        return n;
    }, n => n == buffer.Length && buffer.SequenceEqual(ids.Reverse()));
}

if (selected == 0) throw new ArgumentException("No matching workloads.");

static (string Start, string Common) Layout(string root, string layout)
{
    if (layout == "bare") return (root, root);
    var checkout = Directory.CreateDirectory(Path.Combine(root, "checkout")).FullName;
    var common = Path.Combine(checkout, ".git");
    if (layout != "nested") common = Path.Combine(root, "store");
    Directory.CreateDirectory(common);
    foreach (string entry in new[] { "objects", "refs" })
        Directory.Move(Path.Combine(root, entry), Path.Combine(common, entry));
    File.Move(Path.Combine(root, "HEAD"), Path.Combine(common, "HEAD"));
    File.WriteAllText(Path.Combine(common, "config"),
        File.ReadAllText(Path.Combine(root, "config")).Replace("bare = true", "bare = false"));
    string admin = common;
    if (layout == "linked")
    {
        admin = Directory.CreateDirectory(Path.Combine(common, "worktrees", "one")).FullName;
        File.WriteAllText(Path.Combine(admin, "commondir"), "../..\n");
        File.WriteAllText(Path.Combine(admin, "gitdir"), Path.Combine(checkout, ".git") + "\n");
        File.Copy(Path.Combine(common, "HEAD"), Path.Combine(admin, "HEAD"));
    }
    if (layout != "nested") File.WriteAllText(Path.Combine(checkout, ".git"), $"gitdir: {admin}\n");
    return (Directory.CreateDirectory(Path.Combine(checkout, "src", "tests")).FullName, common);
}
