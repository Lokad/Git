using System.Text;

namespace Lokad.Git.Benchmarks;

internal sealed class IntegrationWorkload : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("lokad-merge-");
    private readonly GitIdentity _actor = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
    private readonly Repository _repo;
    private readonly string _name;
    private readonly GitPath _path = new("file.txt");
    private readonly ObjectId _left, _right, _expected;

    internal IntegrationWorkload(string name, bool sha256)
    {
        _name = name;
        _repo = Repository.Init(_root.FullName, new() { Format = sha256 ? GitObjectFormat.Sha256 : GitObjectFormat.Sha1 });
        string[] lines = Enumerable.Range(0, 2048).Select(i => $"line {i}\n").ToArray();
        var basis = Commit(Blob(), []);
        lines[30] = "left\n";
        _left = Commit(Blob(), [basis]);
        lines[2000] = "right\n";
        _expected = Blob();
        lines[30] = "line 30\n";
        if (name == "merge-conflict") lines[30] = "other\n";
        _right = Commit(Blob(), [basis]);
        _repo.HardReset(_left, _actor);

        ObjectId Blob() => _repo.WriteObject(GitObjectKind.Blob, Encoding.ASCII.GetBytes(string.Concat(lines)));
        ObjectId Commit(ObjectId blob, ObjectId[] parents) => _repo.WriteCommit(
            _repo.WriteTree([new(_path, GitFileMode.Regular, blob)]), parents, _actor, _actor, "step\n"u8);
    }

    internal GitDiffStat Diff() => GitDiffStat.Summarize(_repo.Diff(_left, _right));
    internal GitIntegrationResult Integrate() =>
        _name == "rebase-one" ? _repo.Rebase(_right, _actor) : _repo.Merge(_right, _actor);

    internal bool Check(GitIntegrationResult result)
    {
        if (_name == "merge-conflict")
        {
            if (result.Status != GitIntegrationStatus.Conflicts || result.Head != _left ||
                result.Conflicts is not [{ Kind: GitConflictKind.Content }] ||
                !_repo.ReadIndex().Select(e => e.Stage).SequenceEqual(
                    [GitIndexStage.Base, GitIndexStage.Ours, GitIndexStage.Theirs]) ||
                !File.ReadAllText(Path.Combine(_root.FullName, "file.txt")).Contains("<<<<<<< HEAD\nleft\n=======\nother\n"))
                return false;
            _repo.AbortIntegration();
        }
        else
        {
            ObjectId[] parents = _name == "rebase-one" ? [_right] : [_left, _right];
            if (result.Status != GitIntegrationStatus.Committed || !_repo.ReadCommit(result.Head).Parents.SequenceEqual(parents) ||
                _repo.FindEntry(result.Head, _path)?.Id != _expected || _repo.Status().Count != 0) return false;
            _repo.HardReset(_left, _actor);
        }
        return _repo.Resolve("main") == _left && _repo.Status().Count == 0;
    }

    public void Dispose() => _root.Delete(recursive: true);
}
