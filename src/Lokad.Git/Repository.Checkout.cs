namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Switches to a local branch or detaches at a revision. Carries compatible
    /// staged and unstaged changes. Rejects untracked collisions before applying the plan.</summary>
    public ObjectId Checkout(string revision, GitIdentity committer, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(revision);
        return ChangeWorktree(revision, null, committer, null, cancellationToken);
    }

    /// <summary>Resets the current branch or detached HEAD, index and tracked files to an exact commit.
    /// Requires the effective origin URL in a clone. Untracked collisions must be cleaned separately.</summary>
    public void HardReset(ObjectId target, GitIdentity committer, string? expectedOrigin = null,
        CancellationToken cancellationToken = default)
    {
        CheckFormat(target);
        ChangeWorktree(null, target, committer, expectedOrigin, cancellationToken);
    }

    internal ObjectId ChangeWorktree(string? revision, ObjectId? reset, GitIdentity committer, string? expectedOrigin,
        CancellationToken token, Action<string>? beforeWrite = null)
    {
        ArgumentNullException.ThrowIfNull(committer);
        token.ThrowIfCancellationRequested();
        using var configLock = new GitLockFile(Path.Combine(CommonDirectory, "config"));
        var repo = WorkingCopy(reset.HasValue, expectedOrigin);
        var paths = new WorktreePaths(repo);
        using var transaction = new ReferenceFiles();
        var indexPath = Path.Combine(GitDirectory, "index");
        transaction.Reserve(indexPath);
        var entries = WorktreeIndex.Read(indexPath, Format, token);
        var head = repo.FindReference("HEAD") ?? throw new InvalidDataException("Missing HEAD.");
        var updates = new List<GitReferenceUpdate>();
        ObjectId target;
        if (head.SymbolicTarget is { } current)
        {
            if (!current.StartsWith("refs/heads/", StringComparison.Ordinal))
                throw new NotSupportedException("HEAD must point to a local branch.");
            GitReferenceValue? expected = head.Id is { } id ? new(id) : null;
            updates.Add(new(current, expected, reset.HasValue ? new(reset.Value) : expected));
        }

        if (reset is { } exact)
        {
            target = exact;
            updates.Add(new("HEAD", head.Value, head.SymbolicTarget == null ? new(exact) : head.Value));
        }
        else
        {
            const string heads = "refs/heads/";
            string name = revision!.StartsWith("refs/", StringComparison.Ordinal) ? revision : heads + revision;
            if (revision is "HEAD" or "@") name = head.SymbolicTarget ?? "";
            if (name.StartsWith(heads, StringComparison.Ordinal) && RefName.IsValid(name) &&
                repo.FindReference(name) is { Id: { } branch } found)
            {
                if (found.SymbolicTarget != null) throw new NotSupportedException("Indirect branches are unsupported.");
                target = branch;
                if (name != head.SymbolicTarget)
                {
                    repo.CheckOtherWorktrees(name, token);
                    updates.Add(new(name, found.Value, found.Value));
                }
                else if (head.Id != branch) throw new GitReferenceConflictException(name);
                updates.Add(new("HEAD", head.Value, new(name)));
            }
            else
            {
                target = repo.ResolveCommit(revision, token);
                updates.Add(new("HEAD", head.Value, new(target)));
            }
        }

        using var plan = new WorktreeChanges(repo, paths, token);
        var next = plan.Prepare(head.Id, target, entries, reset.HasValue);
        transaction.Stage(indexPath, stream => WorktreeIndex.Write(stream, Format, next, token), token);
        repo._refs.StageUpdates(transaction, repo, updates, committer,
            reset.HasValue ? $"reset: moving to {target}" : $"checkout: moving to {revision}", token);
        var changed = new List<GitPath>();
        try
        {
            plan.Apply(changed, beforeWrite);
            transaction.Publish(token);
            return target;
        }
        catch (Exception error) when (changed.Count > 0) { throw new GitWorktreeException(changed, error); }
    }

    private void CheckOtherWorktrees(string branch, CancellationToken token)
    {
        if (GitDirectory != CommonDirectory) Check(CommonDirectory);
        string linked = Path.Combine(CommonDirectory, "worktrees");
        if (Directory.Exists(linked))
            foreach (string dir in Directory.EnumerateDirectories(linked))
                if (dir != GitDirectory) Check(dir);

        void Check(string dir)
        {
            token.ThrowIfCancellationRequested();
            string? head = MetadataFile.Read(Path.Combine(dir, "HEAD"), 8192);
            if (head?.StartsWith("ref:", StringComparison.Ordinal) == true && head[4..].Trim() == branch)
                throw new InvalidOperationException("The selected branch is checked out in another working tree.");
        }
    }
}
