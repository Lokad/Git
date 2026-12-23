using Lokad.Git.Fixtures;
using static Lokad.Git.Tests.TestCommits;

namespace Lokad.Git.Tests;

internal static class BranchPruning
{
    public static IEnumerable<object[]> Cases()
    {
        foreach (bool expand in new[] { false, true })
        foreach (bool initial in new[] { false, true })
        {
            yield return [expand, initial, false, false];
            yield return [expand, initial, true, false];
            yield return [expand, initial, false, true];
        }
    }

    internal static async Task Compare(string root, bool mirror, bool protocol, bool expand, bool initial,
        bool separate, bool reftable)
    {
        using var source = new ReaderFixture(false, false);
        var url = new Uri(source.DirectoryPath).AbsoluteUri;
        string old = expand ? "topic" : "topic/child";
        string next = expand ? "topic/child" : "topic";
        string prefix = mirror ? "refs/heads/" : "refs/remotes/origin/";
        string expected = Path.Combine(root, "expected");
        string actual = Path.Combine(root, "actual");
        Task Create(string name) => GitCli.RunAsync(source.DirectoryPath, "update-ref", "refs/heads/" + name, source.TaggedCommitId);
        Task Clone(string path) => GitCli.RunAsync(root, "clone", "-q", mirror ? "--mirror" : "--no-local",
            reftable ? "--ref-format=reftable" : "--ref-format=files", url, path);

        if (initial) await Create(old);
        await Clone(expected);
        if (reftable) await Clone(actual);
        var repo = reftable ? Repository.Open(actual) : Repository.Clone(url, actual, bare: mirror);
        var options = mirror
            ? new GitFetchOptions { Prune = true, RefSpecs = ["+refs/*:refs/*"], Tags = GitFetchTags.All }
            : new GitFetchOptions { Prune = true };
        Task<GitFetchResult> Fetch() => protocol
            ? repo.FetchOverProtocolAsync(new GitCliConnection(source.DirectoryPath, "upload-pack"),
                repo.FindRemote("origin")!, Ada, options, null, default)
            : repo.FetchAsync("origin", Ada, options);
        async Task<GitFetchResult> CompareFetch()
        {
            await GitCli.RunAsync(expected, "fetch", "-p", "origin");
            var result = await Fetch();
            Assert.Equal(await GitCli.RunAsync(expected, "show-ref", "--dereference"),
                await GitCli.RunAsync(actual, "show-ref", "--dereference"));
            Assert.Empty(Directory.GetFiles(repo.GitDirectory, "*.lock", SearchOption.AllDirectories));
            return result;
        }

        if (!initial)
        {
            await Create(old);
            await CompareFetch();
        }
        Assert.Equal(source.TaggedCommitId, repo.Resolve(prefix + old).ToString());
        if (!reftable) Assert.Equal(!initial, File.Exists(Path.Combine(repo.CommonDirectory, prefix + old)));
        await GitCli.RunAsync(source.DirectoryPath, "update-ref", "-d", "refs/heads/" + old);
        if (separate) await CompareFetch();
        await Create(next);
        string advance = source.Commit(source.TipTreeId, source.TipId, 1700000400, "advance\n");
        await GitCli.RunAsync(source.DirectoryPath, "update-ref", "refs/heads/main", advance);
        var result = await CompareFetch();
        Assert.Null(repo.FindReference(prefix + old));
        Assert.Equal(source.TaggedCommitId, repo.Resolve(prefix + next).ToString());
        Assert.Equal(advance, repo.Resolve(prefix + "main").ToString());
        Assert.Equal(ObjectId.Parse(advance), result.FetchHead);
        Assert.Equal(result.FetchHead, repo.Resolve("FETCH_HEAD"));
        Assert.Empty((await CompareFetch()).Updates);
        await GitCli.RunAsync(actual, "fsck", "--strict");
    }
}
