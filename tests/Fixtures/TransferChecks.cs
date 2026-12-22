namespace Lokad.Git.Fixtures;

// Only run against disposable generated fixtures with a three-commit main branch.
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

        var mirror = await Repository.CloneAsync(url, Path.Combine(root, "mirror"),
            bare: true, transfer: services, cancellationToken: token);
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
        if (fetched.FetchHead != tip || !exact.IsShallow(tip) || exact.FindReference("HEAD")?.Id != null ||
            exact.EnumerateReferences(token).Any() || exact.ReadIndex(token).Count != 0)
            throw new InvalidDataException("Exact fetch must leave branches, HEAD and the index alone.");
        if (exact.Checkout(tip.ToString(), actor, token) != tip)
            throw new InvalidDataException("Wrong shallow checkout.");
        await Fetch(new() { ExactCommit = tip, Deepen = 1 });
        if (!exact.IsShallow(parent) || exact.Resolve("HEAD~1") != parent)
            throw new InvalidDataException("Wrong deepen result.");
        await Fetch(new() { ExactCommit = tip, Unshallow = true });
        if (exact.IsShallow(parent) || exact.Resolve("HEAD~2") != first)
            throw new InvalidDataException("Wrong unshallow result.");
        // Make a fallback to either the remote default branch or stale FETCH_HEAD observable.
        exact.Checkout(first.ToString(), actor, token);
        var missing = ObjectId.Parse(new string('1', tip.ToString().Length));
        try
        {
            await Fetch(new() { ExactCommit = missing, Depth = 1 });
            throw new InvalidDataException("Missing commit was accepted.");
        }
        catch (GitFetchRejectedException) { }
        if (exact.Resolve("HEAD") != first || exact.FindReference("HEAD")?.SymbolicTarget != null ||
            exact.Resolve("FETCH_HEAD") != tip || exact.EnumerateReferences(token).Any() ||
            exact.CompareStaged(token).Count != 0 || exact.CompareUnstaged(cancellationToken: token).Count != 0)
            throw new InvalidDataException("Rejected exact fetch changed local state.");
    }

    internal static async Task VerifyPushAsync(string url, string root, Repository clone, GitTransferOptions services,
        CancellationToken token)
    {
        const string branch = "refs/heads/interop", tag = "refs/tags/interop-tag";
        var actor = new GitIdentity("Ada", "ada@example.org", DateTimeOffset.FromUnixTimeSeconds(1700001100));
        var tip = clone.ResolveCommit("HEAD");
        var blob = clone.WriteObject(GitObjectKind.Blob, "published\n"u8);
        var tree = clone.WriteTree([new(new GitPath("release"), GitFileMode.Regular, blob)], token);
        var commit = clone.WriteCommit(tree, [tip], actor, actor, "release\n"u8, cancellationToken: token);
        var annotation = clone.CreateAnnotatedTag("interop-tag", commit, actor, "publication\n"u8, token);
        Task<GitPushResult> Push(params GitPushUpdate[] updates) =>
            clone.PushAsync("origin", updates, actor, new() { Atomic = true }, services, token);
        Task<IReadOnlyDictionary<string, ObjectId>> Inspect() =>
            clone.ReadPushReferencesAsync("origin", transfer: services, cancellationToken: token);
        var result = await Push(new(branch, commit, Lease: new(null)), new(tag, annotation, Lease: new(null)));
        if (result.Updates.Any(r => r.Status != GitPushStatus.Updated) || result.PackedObjects != 4)
            throw new InvalidDataException("Branch or tag publication failed.");
        var fresh = await Repository.CloneAsync(url, Path.Combine(root, "published"), "interop",
            transfer: services, cancellationToken: token);
        if (fresh.Resolve("HEAD") != commit || fresh.PeelTag("interop-tag") != commit ||
            fresh.ReadText(commit, new("release")) != "published\n")
            throw new InvalidDataException("Published checkout does not match the push.");
        var stale = await Push(new(branch, tip, Lease: new(tip)), new(tag, null));
        var refs = await Inspect();
        if (stale.Updates.Any(r => r.Status != GitPushStatus.Rejected) || refs[branch] != commit || refs[tag] != annotation)
            throw new InvalidDataException("A stale lease changed remote state.");
        var deleted = await Push(new(branch, null, Lease: new(commit)), new(tag, null, Lease: new(annotation)));
        refs = await Inspect();
        if (deleted.Updates.Any(r => r.Status != GitPushStatus.Updated) || refs.ContainsKey(branch) || refs.ContainsKey(tag))
            throw new InvalidDataException("Conditional deletion failed.");
    }
}
