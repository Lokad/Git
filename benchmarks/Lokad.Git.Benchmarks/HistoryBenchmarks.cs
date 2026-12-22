using System.Security.Cryptography;
using System.Text;
using BenchmarkDotNet.Attributes;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

[MemoryDiagnoser]
public class HistoryBenchmarks
{
    private const int CommitCount = 1000;
    private const int Width = 1000;
    private const int Depth = 32;
    private readonly GitPath _wide = new("wide/file0999");
    private readonly GitPath _deep = new(string.Concat(Enumerable.Repeat("dir/", Depth)) + "target");
    private ReaderFixture _fixture = null!;
    private Repository _repository = null!;
    private ObjectId _tip, _previous;
    internal string DirectoryPath => _fixture.DirectoryPath;
    internal ObjectId Tip => _tip;
    internal ObjectId Previous => _previous;
    internal IReadOnlyList<ObjectId> Commits { get; private set; } = [];
    internal GitPath Wide => _wide;
    internal GitPath Deep => _deep;

    [GlobalSetup]
    public void Setup()
    {
        _fixture = new ReaderFixture(sha256: false, packed: false, empty: true);
        var rows = new List<(string Id, string Type, byte[] Data)>();
        var blobs = Enumerable.Range(0, Width + 1)
            .Select(i => Add("blob", Encoding.ASCII.GetBytes(FormattableString.Invariant($"Content {i}\n"))))
            .ToArray();

        var deep = Tree([("100644 target", blobs[0])]);
        for (int i = 1; i < Depth; i++)
            deep = Tree([("40000 dir", deep)]);

        (string Entry, string Id)[] files = Enumerable.Range(0, Width)
            .Select(i => (FormattableString.Invariant($"100644 file{i:D4}"), blobs[i])).ToArray();
        var wide = Tree(files);
        files[^1].Id = blobs[^1];
        var changed = Tree(files);

        // Each commit updates the version file until the final commit, which
        // changes only the last file in wide/ and leaves the deep tree intact.
        var commits = new ObjectId[CommitCount];
        Commits = commits;
        for (int i = 0; i < commits.Length; i++)
        {
            bool last = i == commits.Length - 1;
            var version = blobs[(last ? i - 1 : i) % Width];
            var tree = Tree([("40000 dir", deep), ("100644 version", version),
                ("40000 wide", last ? changed : wide)]);
            var parent = i == 0 ? "" : $"parent {commits[i - 1]}\n";
            var identity = FormattableString.Invariant($"Builder <builder@example.org> {1700000000 + i} +0000\n");
            var commit = $"tree {tree}\n{parent}author {identity}committer {identity}\nUpdate snapshot\n";
            commits[i] = ObjectId.Parse(Add("commit", Encoding.ASCII.GetBytes(commit)));
        }
        PackFixture.Write(Path.Combine(_fixture.DirectoryPath, "objects", "pack"), false, rows);
        _tip = commits[^1];
        _previous = commits[^2];
        File.WriteAllText(Path.Combine(_fixture.DirectoryPath, "refs", "heads", "main"), _tip + "\n");
        _repository = Repository.Open(_fixture.DirectoryPath);

        var before = new GitTreeEntry(_wide, GitFileMode.Regular, ObjectId.Parse(blobs[^2]));
        var after = new GitTreeEntry(_wide, GitFileMode.Regular, ObjectId.Parse(blobs[^1]));
        if (_repository.ResolveCommit("main") != _tip || WalkFromFreshOpen() != CommitCount ||
            WalkFirstParent() != CommitCount || CountChangedPaths() != 1 ||
            !_repository.WalkFirstParent(_tip, int.MaxValue).Select(c => c.Id).SequenceEqual(commits.Reverse()) ||
            CompareFromFreshOpen() != 1 || FindWide() != after ||
            FindDeep() != new GitTreeEntry(_deep, GitFileMode.Regular, ObjectId.Parse(blobs[0])) ||
            _repository.Compare(_previous, _tip).Single() is not { Kind: GitChangeKind.Modified } edit ||
            edit.Before != before || edit.After != after)
        {
            throw new InvalidOperationException("The generated history produced unexpected results.");
        }

        string Tree(IEnumerable<(string Entry, string Id)> entries)
        {
            using var tree = new MemoryStream();
            foreach (var (entry, id) in entries)
            {
                tree.Write(Encoding.ASCII.GetBytes(entry));
                tree.WriteByte(0);
                tree.Write(Convert.FromHexString(id));
            }
            return Add("tree", tree.ToArray());
        }

        string Add(string type, byte[] data)
        {
            var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"{type} {data.Length}\0"));
            var id = Convert.ToHexStringLower(SHA1.HashData([.. header, .. data]));
            rows.Add((id, type, data));
            return id;
        }
    }

    [GlobalCleanup]
    public void Cleanup() => _fixture?.Dispose();

    [Benchmark]
    public int WalkFirstParent() => _repository.WalkFirstParent(_tip, int.MaxValue).Count();

    [Benchmark]
    public int WalkFromFreshOpen() =>
        Repository.Open(_fixture.DirectoryPath).WalkFirstParent(_tip, int.MaxValue).Count();

    [Benchmark]
    public GitTreeEntry? FindWide() => _repository.FindEntry(_tip, _wide);

    [Benchmark]
    public GitTreeEntry? FindDeep() => _repository.FindEntry(_tip, _deep);

    [Benchmark]
    public int CompareFromFreshOpen() =>
        Repository.Open(_fixture.DirectoryPath).Compare(_previous, _tip).Count();

    [Benchmark]
    public int CountChangedPaths() => _repository.Compare(_previous, _tip).Count();
}
