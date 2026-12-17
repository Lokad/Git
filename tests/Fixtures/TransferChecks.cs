namespace Lokad.Git.Fixtures;

// Run against generated fixtures with a three-commit main branch. All mutations
// are confined to newly initialized destinations under the test directory.
internal static class TransferChecks
{
    internal static async Task VerifyAsync(string url, string root, Repository clone, GitTransferOptions services,
        CancellationToken token)
    {
        var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
        var tip = clone.Resolve("HEAD");
        var parent = clone.Resolve("HEAD~1");
        var first = clone.Resolve("HEAD~2");
        if ((await clone.FetchAsync("origin", actor, transfer: services, cancellationToken: token)).ReceivedBytes != 0)
            throw new InvalidDataException("Unchanged clone received a pack.");

        var mirror = await Repository.CloneBareAsync(url, Path.Combine(root, "mirror"), transfer: services, cancellationToken: token);
        mirror.UpdateReferences([new("refs/heads/main", new(tip), new(first)),
            new("refs/heads/stale", null, new(parent))], actor, "prepare mirror");
        var options = new GitFetchOptions { Force = true, RefSpecs = ["*:*"], Tags = GitFetchTags.All, Prune = true };
        await mirror.FetchAsync("origin", actor, options, services, token);
        if (mirror.Resolve("HEAD") != tip || mirror.FindReference("refs/heads/stale") != null)
            throw new InvalidDataException("Mirror update or pruning failed.");

        var exact = Repository.Init(Path.Combine(root, "exact"), new() { Format = clone.Format });
        exact.AddRemote("origin", url);
        Task<GitFetchResult> Fetch(GitFetchOptions selection) => exact.FetchAsync("origin", actor, selection, services, token);
        var fetched = await Fetch(new() { ExactCommit = tip, Depth = 1 });
        if (fetched.FetchHead != tip || !exact.IsShallow(tip) || exact.Checkout("FETCH_HEAD", actor, token) != tip)
            throw new InvalidDataException("Wrong shallow checkout.");
        await Fetch(new() { ExactCommit = tip, Deepen = 1 });
        if (!exact.IsShallow(parent) || exact.Resolve("HEAD~1") != parent)
            throw new InvalidDataException("Wrong deepen result.");
        await Fetch(new() { ExactCommit = tip, Unshallow = true });
        if (exact.IsShallow(parent) || exact.Resolve("HEAD~2") != first)
            throw new InvalidDataException("Wrong unshallow result.");
        var missing = ObjectId.Parse(new string('1', tip.ToString().Length));
        try
        {
            await Fetch(new() { ExactCommit = missing, Depth = 1 });
            throw new InvalidDataException("Missing commit was accepted.");
        }
        catch (GitFetchRejectedException) { }
        if (exact.Resolve("HEAD") != tip || exact.FindReference("HEAD")?.SymbolicTarget != null)
            throw new InvalidDataException("Rejected fetch changed HEAD.");
    }
}
