using System.Text;

namespace Lokad.Git.Tests;

internal static class TestCommits
{
    internal static readonly GitIdentity Author = new("A. Writer", "writer@example.org",
        DateTimeOffset.FromUnixTimeSeconds(1700001100).ToOffset(TimeSpan.FromMinutes(-210)));
    internal static readonly GitIdentity Actor = new("C. Editor", "editor@example.org",
        DateTimeOffset.FromUnixTimeSeconds(1700001500).ToOffset(TimeSpan.FromMinutes(345)));
    internal static readonly GitIdentity Ada = new("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));

    internal static ObjectId Commit(Repository repo, ObjectId[] parents, params (string Name, string Data)[] files)
    {
        var entries = files.Select(f => new GitTreeEntry(new GitPath(f.Name), GitFileMode.Regular,
            repo.WriteObject(GitObjectKind.Blob, Encoding.UTF8.GetBytes(f.Data)))).ToArray();
        return repo.WriteCommit(repo.WriteTree(entries), parents, Author, Actor, "subject\n"u8);
    }
}
