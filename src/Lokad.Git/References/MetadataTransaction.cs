namespace Lokad.Git;

internal enum MetadataWriteStep { Lock, Write, Publish }

// Git reserves each destination by the presence of its .lock file. Keep
// that reservation across all renames. The lock holds the previous contents
// for rollback, and a private sibling holds the staged replacement.
internal sealed class MetadataTransaction(Action<MetadataWriteStep, string>? before = null) : IDisposable
{
    private readonly Dictionary<string, GitLockFile> _locks = new(StringComparer.Ordinal);
    private readonly List<Change> _changes = [];
    private List<string>? _retired;
    private bool _finished;

    // Immutable files must remain available until all manifests commit.
    internal void Retire(string path) => (_retired ??= []).Add(path);

    private sealed record Change(string Path, bool Existed, GitLockFile Backup, GitLockFile? Replacement);

    internal string StagedPath(string path) => _changes.Single(c => c.Path == path).Replacement?.Path ??
        throw new InvalidOperationException("No staged file.");

    internal void Reserve(string path)
    {
        if (_locks.ContainsKey(path)) return;
        before?.Invoke(MetadataWriteStep.Lock, path);
        var attributes = new FileInfo(path).Attributes;
        if (attributes != (FileAttributes)(-1) &&
            (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
            throw new IOException("A Git metadata destination is a directory or link.");
        _locks.Add(path, new GitLockFile(path, preservePermissions: true));
    }

    internal void Stage(string path, Action<Stream>? write, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var backup = _locks[path];
        bool exists = File.Exists(path);
        if (!exists && write == null) return;
        before?.Invoke(MetadataWriteStep.Write, path);
        if (exists) Copy(path, backup.Content, token);
        backup.Prepare(durable: false);
        GitLockFile? replacement = null;
        if (write != null)
        {
            string temporary = Path.Combine(Path.GetDirectoryName(path)!, "." + Path.GetRandomFileName());
            replacement = new GitLockFile(path, preservePermissions: true, temporary: temporary);
        }
        _changes.Add(new Change(path, exists, backup, replacement));
        if (replacement != null)
        {
            write!(replacement.Content);
            token.ThrowIfCancellationRequested();
            replacement.Prepare();
        }
    }

    internal static void Copy(string path, Stream output, CancellationToken token)
    {
        using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        Span<byte> buffer = stackalloc byte[8192];
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int count = source.Read(buffer);
            if (count == 0) return;
            output.Write(buffer[..count]);
        }
    }

    internal void Publish(CancellationToken token)
    {
        if (_finished) throw new InvalidOperationException("Reference transaction already ended.");
        _finished = true;
        token.ThrowIfCancellationRequested();
        int applied = 0;
        try
        {
            // Cancellation can no longer abort the transaction. A failure at
            // any later rename restores previous files in reverse order.
            foreach (var item in _changes)
            {
                before?.Invoke(MetadataWriteStep.Publish, item.Path);
                if (item.Replacement == null) File.Delete(item.Path);
                else item.Replacement.Commit(overwrite: item.Existed);
                applied++;
            }
        }
        catch (Exception failure)
        {
            List<Exception>? errors = null;
            while (applied > 0)
            {
                var item = _changes[--applied];
                try
                {
                    if (item.Existed) item.Backup.Commit(overwrite: true);
                    else File.Delete(item.Path);
                }
                catch (Exception rollback)
                {
                    (errors ??= [failure]).Add(rollback);
                }
            }
            if (errors != null)
                throw new AggregateException("Unable to restore all reference files. Inspect the repository.", errors);
            throw;
        }

        if (_retired == null) return;
        foreach (var path in _retired)
        {
            // An old reader can keep a retired table open on Windows.
            // A leftover unlisted table does not affect the new snapshot.
            try { File.Delete(path); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }

    public void Dispose()
    {
        List<Exception>? failures = null;
        foreach (var change in _changes)
            if (change.Replacement != null) Release(change.Replacement);
        foreach (var file in _locks.Values) Release(file);
        if (failures != null) throw new AggregateException("Could not release all reference locks.", failures);

        void Release(GitLockFile file)
        {
            try { file.Dispose(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                (failures ??= []).Add(error);
            }
        }
    }
}
