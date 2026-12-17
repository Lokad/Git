namespace Lokad.Git;

/// <summary>A Git writer already owns a required lock. Stale locks are never removed automatically.</summary>
public sealed class GitLockException : IOException
{
    internal GitLockException() : base("A required Git lock already exists.") { }
}

// A lock becomes ours only after exclusive creation. Closing the handle does
// not release the reservation. Publishing moves it to the final name.
internal sealed class GitLockFile : IDisposable
{
    private readonly string _destination;
    private readonly string _path;
    private readonly FileStream _stream;
    private bool _owned;
    private bool _prepared;

    internal GitLockFile(string destination)
    {
        _destination = destination;
        _path = destination + ".lock";
        try
        {
            _stream = new FileStream(_path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            _owned = true;
        }
        catch (IOException) when (File.Exists(_path) || Directory.Exists(_path))
        {
            throw new GitLockException();
        }
    }

    internal Stream Content => _stream;

    internal void Prepare()
    {
        if (_prepared) return;
        _stream.Flush(flushToDisk: true);
        _stream.Dispose();
        _prepared = true;
    }

    internal void Commit(bool overwrite)
    {
        ObjectDisposedException.ThrowIf(!_owned, this);
        Prepare();
        File.Move(_path, _destination, overwrite);
        _owned = false;
    }

    public void Dispose()
    {
        if (!_owned) return;
        _owned = false;
        try { _stream.Dispose(); }
        finally { File.Delete(_path); }
    }
}
