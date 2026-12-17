namespace Lokad.Git;

/// <summary>Tag selection in addition to the explicit fetch refspecs.</summary>
public enum GitFetchTags
{
    /// <summary>Follow missing tags pointing into the transferred history.</summary>
    Auto,
    /// <summary>Fetch every advertised tag.</summary>
    All,
    /// <summary>Only fetch tags selected explicitly by a refspec.</summary>
    None
}

/// <summary>Controls a single fetch. Fetching never updates working files.</summary>
public sealed class GitFetchOptions
{
    /// <summary>Override the remote's configured fetch refspecs for this call.</summary>
    public IReadOnlyList<string>? RefSpecs { get; init; }
    /// <summary>Delete stale refs only in destinations covered by the active refspecs.</summary>
    public bool Prune { get; init; }
    /// <summary>Permit non-fast-forward branch and tag updates.</summary>
    public bool Force { get; init; }
    /// <summary>Additional tag policy. Defaults to following new reachable tags.</summary>
    public GitFetchTags Tags { get; init; }
    /// <summary>Replace this worktree's FETCH_HEAD after a successful transfer.</summary>
    public bool WriteFetchHead { get; init; } = true;
}

/// <summary>Outcome of a single successful transfer. Received bytes count compressed pack bytes.</summary>
public sealed record GitFetchResult(IReadOnlyList<GitReferenceUpdate> Updates, ObjectId? FetchHead,
    int ReceivedObjects, long ReceivedBytes);

/// <summary>A requested fetch would overwrite a protected destination or could not deliver a requested ref.</summary>
public sealed class GitFetchRejectedException : InvalidOperationException
{
    internal GitFetchRejectedException(string reason) : base(reason) { }
}
