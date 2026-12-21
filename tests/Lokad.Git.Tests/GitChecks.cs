using System.Buffers.Binary;
using System.Text;
using Lokad.Git.Fixtures;

namespace Lokad.Git.Tests;

internal static class GitChecks
{
    internal static int IndexVersion(string path) => BinaryPrimitives.ReadInt32BigEndian(File.ReadAllBytes(path).AsSpan(4));

    internal static async Task AssertRawDiff(ReaderFixture f, Repository repo, ObjectId? a, ObjectId b,
        GitCompareOptions? options, string flag)
    {
        string[] endpoints = a.HasValue ? [a.Value.ToString(), b.ToString()] : ["--root", b.ToString()];
        var expected = await GitCli.RunAsync(f.DirectoryPath,
            ["diff-tree", "-r", "--raw", "--no-commit-id", "--no-abbrev", "-z", flag, .. endpoints]);
        using var output = new MemoryStream();
        string Mode(GitTreeEntry? e) => Convert.ToString((int)(e?.Mode ?? 0), 8).PadLeft(6, '0');
        string Id(GitTreeEntry? e) => e?.Id.ToString() ?? new string('0', b.ToString().Length);
        foreach (var c in repo.Compare(a, b, options))
        {
            var status = c.Kind switch
            {
                GitChangeKind.Added => "A",
                GitChangeKind.Deleted => "D",
                GitChangeKind.TypeChanged => "T",
                GitChangeKind.Renamed => FormattableString.Invariant($"R{c.Similarity:000}"),
                _ => "M"
            };
            output.Write(Encoding.ASCII.GetBytes($":{Mode(c.Before)} {Mode(c.After)} {Id(c.Before)} {Id(c.After)} {status}\0"));
            if (c.Kind == GitChangeKind.Renamed)
            {
                output.Write(c.Before!.Value.Path.Bytes);
                output.WriteByte(0);
            }
            output.Write(c.Path.Bytes);
            output.WriteByte(0);
        }
        Assert.Equal(expected, output.ToArray());
    }
}
