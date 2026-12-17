using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Benchmarks;

internal sealed partial class Workloads
{
    // One long-lived caller. Request order and expected report rows come
    // directly from the generator. Each publication adds one pack.
    internal sealed record Revision(string Pack, ObjectId Tip, ObjectId Tag, ObjectId Release,
        ObjectId Revert, ObjectId[] Changes);
    internal sealed record Report(ObjectId Tip, ObjectId Release, string? Description,
        (ObjectId Id, string[] Paths)[] Changes, ObjectId First, string Version, int CacheCount);

    internal Revision[] Releases(int history, int updates)
    {
        var parent = Graph(history, merges: true)[^1];
        var revisions = new Revision[updates];
        var stage = Path.Combine(DirectoryPath, "pending");
        int date = history;
        for (int i = 0; i < updates; i++)
        {
            _rows.Clear();
            var content = Add("blob", Encoding.UTF8.GetBytes($"notes for build {i}\n"));
            var one = Add("blob", Encoding.UTF8.GetBytes($"{i}.1\n"));
            var two = Add("blob", Encoding.UTF8.GetBytes($"{i}.2\n"));
            var original = Tree([("100644 old name", content), ("100644 version", one)]);
            var renamed = Tree([("100644 new name", content), ("100644 version", one)]);
            var updated = Tree([("100644 old name", content), ("100644 version", two)]);
            var release = Commit(original, date++, parent);
            var bump = Commit(updated, date++, release);
            var rename = Commit(renamed, date++, release);
            var revert = Commit(original, date++, bump);
            var tip = Commit(renamed, date++, revert, rename);
            bool moved = i % 2 == 1;
            var target = moved ? revert : release;
            var tag = Add("tag", Encoding.UTF8.GetBytes($"object {target}\ntype commit\ntag v1\n" +
                "tagger Build <build@example.org> 1700000100 +0000\n\nRelease\n"));
            var pack = PackFixture.Write(stage, sha256, _rows);
            revisions[i] = new Revision(pack, tip, tag, target, revert, moved ? [rename] : [revert, rename, bump]);
            parent = tip;
        }
        return revisions;
    }

    internal sealed class Replay(Workloads source, Revision[] revisions)
    {
        private readonly GitPath _path = new("version");
        private readonly Dictionary<ObjectId, string> _versions = [];
        private Repository _repo = Repository.Open(source.DirectoryPath);

        internal void Publish(int index)
        {
            var revision = revisions[index];
            MovePack(revision, publish: true);
            Update("refs/heads/main", revision.Tip);
            Update("refs/tags/v1", revision.Tag);
        }

        private void Update(string name, ObjectId id)
        {
            string path = Path.Combine(source.DirectoryPath, name);
            File.WriteAllText(path + ".lock", id + "\n");
            File.Move(path + ".lock", path, overwrite: true);
        }

        private void MovePack(Revision revision, bool publish)
        {
            foreach (string extension in publish ? new[] { ".pack", ".idx" } : new[] { ".idx", ".pack" })
            {
                string pending = Path.ChangeExtension(revision.Pack, extension);
                string active = Path.Combine(source.Packs, Path.GetFileName(pending));
                if (publish) File.Move(pending, active);
                else File.Move(active, pending);
            }
        }

        internal void Reset()
        {
            foreach (var revision in revisions) MovePack(revision, publish: false);
            _versions.Clear();
            _repo = Repository.Open(source.DirectoryPath);
        }

        internal Report Read()
        {
            var release = _repo.ResolveCommit("v1");
            var tip = _repo.ResolveCommit("main");
            var description = _repo.DescribeTag(tip);
            var changes = _repo.WalkRange(release, tip).Where(c => c.Parents.Count == 1)
                .Select(c => (c.Id, _repo.Compare(c.Parents[0], c.Id).Select(x => x.Path.ToString()).ToArray()))
                .ToArray();
            string current = Version(tip);
            var first = _repo.WalkFirstParent(tip, int.MaxValue).TakeWhile(c => Version(c.Id) == current).Last();
            return new Report(tip, release, description, changes, first.Id, current, _versions.Count);
        }

        private string Version(ObjectId commit)
        {
            var id = _repo.FindEntry(commit, _path)!.Value.Id;
            if (!_versions.TryGetValue(id, out string? value))
                _versions.Add(id, value = _repo.ReadText(commit, _path));
            return value;
        }

        internal void Check(int index, Report result, bool git = false)
        {
            var revision = revisions[index];
            if (result.Tip != revision.Tip || result.Release != revision.Release || result.Description != "v1" ||
                result.First != revision.Revert || result.Version != $"{index}.1\n" || result.CacheCount != 2 * (index + 1) ||
                !result.Changes.Select(c => c.Id).SequenceEqual(revision.Changes))
                throw new InvalidDataException("Incorrect release report.");
            foreach (var (id, paths) in result.Changes)
            {
                var rename = revision.Changes.Length == 1 || id == revision.Changes[1];
                if (!paths.SequenceEqual(rename ? new[] { "new name", "old name" } : ["version"]))
                    throw new InvalidDataException("Incorrect release paths.");
            }
            if (!git) return;
            var expected = new StringBuilder();
            foreach (var (id, paths) in result.Changes)
                expected.Append(id).Append("\n\n").AppendJoin('\n', paths).Append('\n');
            var actual = GitCli.RunAsync(source.DirectoryPath, "log", "--no-merges", "--no-renames",
                "--format=%H", "--name-only", "v1..main").GetAwaiter().GetResult();
            if (!actual.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(expected.ToString())))
                throw new InvalidDataException("Git release report differs.");
        }
    }
}
