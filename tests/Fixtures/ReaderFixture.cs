using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Lokad.Git.Fixtures;

// A disposable bare repository. Its byte-level oracle is shared by tests and
// benchmarks, and checked independently by the opt-in Git suite.
internal sealed class ReaderFixture : IDisposable
{
    internal const string FilePath = "docs/read me.txt";
    internal static byte[] FileContent => "Documentation\nSecond edition.\n"u8.ToArray();
    internal static byte[] TaggedFileContent => "Documentation\nFirst edition.\n"u8.ToArray();

    internal string DirectoryPath { get; } = Directory.CreateTempSubdirectory("lokad-git-").FullName;
    internal string FirstCommitId { get; } = "";
    internal string TaggedCommitId { get; } = "";
    internal string TaggedBlobId { get; } = "";
    internal string TipId { get; } = "";
    internal string TipTreeId { get; } = "";
    internal string TagId { get; } = "";
    internal string BlobId { get; } = "";
    internal IReadOnlyList<(string Id, string Type, byte[] Data)> Objects => _objects;

    private readonly List<(string Id, string Type, byte[] Data)> _objects = [];
    private readonly bool _sha256;

    internal ReaderFixture(bool sha256, bool packed, bool empty = false)
    {
        _sha256 = sha256;
        try
        {
            Directory.CreateDirectory(Path.Combine(DirectoryPath, "objects", "pack"));
            Directory.CreateDirectory(Path.Combine(DirectoryPath, "refs", "heads"));
            Directory.CreateDirectory(Path.Combine(DirectoryPath, "refs", "tags"));
            Write("HEAD", "ref: refs/heads/main\n");
            Write("config", "[core]\n\tbare = true\n\trepositoryformatversion = " +
                (sha256 ? "1\n[extensions]\n\tobjectformat = sha256\n" : "0\n"));
            if (empty)
                return;

            var old = Add("blob", "Initial text\n"u8.ToArray());
            var initial = Tree(("100644 old.txt", old));
            FirstCommitId = Commit(initial, null, 1700000000, "Initial commit\n");

            var link = Add("blob", Encoding.UTF8.GetBytes(FilePath));
            var script = Add("blob", "#!/bin/sh\nexit 0\n"u8.ToArray());
            TaggedBlobId = Add("blob", TaggedFileContent);
            var tagged = Tree(
                ("40000 docs", Tree(("100644 read me.txt", TaggedBlobId))),
                ("120000 link", link),
                ("160000 module", FirstCommitId),
                ("100644 old.txt", old),
                ("100644 run.sh", script));
            TaggedCommitId = Commit(tagged, FirstCommitId, 1700000100, "Add documentation\n");
            TagId = Add("tag", Encoding.UTF8.GetBytes(
                $"object {TaggedCommitId}\ntype commit\ntag v1\n" +
                "tagger Ty Tagger <ty@example.org> 1700000120 +0000\n\nFirst release\n"));

            BlobId = Add("blob", FileContent);
            TipTreeId = Tree(
                ("100644 data.bin", Add("blob", [0, 1, 2, 127, 128, 255, 10])),
                ("40000 docs", Tree(("100644 read me.txt", BlobId))),
                ("120000 link", link),
                ("160000 module", FirstCommitId),
                ("100755 run.sh", script));
            TipId = Commit(TipTreeId, TaggedCommitId, 1700000200, "Update documentation\n\nSecond edition.\n");

            Write("refs/heads/main", TipId + "\n");
            Write("refs/tags/light", FirstCommitId + "\n");
            Write("refs/tags/v1", TagId + "\n");
            if (packed)
                Repack();
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    internal void Repack()
    {
        if (_objects.Count == 0 || File.Exists(Path.Combine(DirectoryPath, "packed-refs")))
            return;

        PackFixture.Write(Path.Combine(DirectoryPath, "objects", "pack"), _sha256, _objects);
        Write("packed-refs.tmp", "# pack-refs with: peeled fully-peeled sorted \n" +
            $"{TipId} refs/heads/main\n{FirstCommitId} refs/tags/light\n{TagId} refs/tags/v1\n^{TaggedCommitId}\n");
        File.Move(Path.Combine(DirectoryPath, "packed-refs.tmp"), Path.Combine(DirectoryPath, "packed-refs"));
        foreach (var name in new[] { "refs/heads/main", "refs/tags/light", "refs/tags/v1" })
            File.Delete(Path.Combine(DirectoryPath, name));
        foreach (var obj in _objects)
            File.Delete(LoosePath(obj.Id));
    }

    internal string Commit(string tree, string? parent, int time, string message)
    {
        var parentLine = parent == null ? "" : $"parent {parent}\n";
        var author = FormattableString.Invariant($"author Ada Author <ada@example.org> {time} +0530\n");
        var committer = FormattableString.Invariant($"committer Cy Committer <cy@example.org> {time + 10} -0330\n");
        return Add("commit", Encoding.UTF8.GetBytes($"tree {tree}\n{parentLine}{author}{committer}\n{message}"));
    }

    internal string Tree(params (string Entry, string Id)[] entries)
    {
        using var tree = new MemoryStream();
        foreach (var (entry, id) in entries)
        {
            tree.Write(Encoding.UTF8.GetBytes(entry));
            tree.WriteByte(0);
            tree.Write(Convert.FromHexString(id));
        }
        return Add("tree", tree.ToArray());
    }

    private string Add(string type, byte[] data)
    {
        var id = WriteLoose(type, data);
        _objects.Add((id, type, data));
        return id;
    }

    // Let streaming workloads add an isolated object without retaining the source buffer.
    internal string WriteLoose(string type, byte[] data)
    {
        var header = Encoding.ASCII.GetBytes(FormattableString.Invariant($"{type} {data.Length}\0"));
        byte[] raw = [.. header, .. data];
        var id = Convert.ToHexStringLower(_sha256 ? SHA256.HashData(raw) : SHA1.HashData(raw));
        var path = LoosePath(id);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var file = File.Create(path);
        using var zlib = new ZLibStream(file, CompressionLevel.Fastest);
        zlib.Write(raw);
        return id;
    }

    private string LoosePath(string id) => Path.Combine(DirectoryPath, "objects", id[..2], id[2..]);

    private void Write(string name, string content) => File.WriteAllText(Path.Combine(DirectoryPath, name), content);

    public void Dispose() => Directory.Delete(DirectoryPath, recursive: true);
}
