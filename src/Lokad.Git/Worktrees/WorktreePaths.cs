using System.Text;

namespace Lokad.Git;

internal enum DiskKind { Missing, File, Directory, Link }

// Keep filesystem rules out of the byte-oriented tree and index readers.
internal sealed class WorktreePaths
{
    internal static readonly UTF8Encoding Utf8 = new(false, true);
    internal string Root { get; }
    internal bool IgnoreCase { get; }
    internal bool FileMode { get; }
    internal bool Symlinks { get; }
    internal StringComparer Comparer => IgnoreCase ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal WorktreePaths(Repository repo)
    {
        Root = repo.WorkingDirectory ?? throw new InvalidOperationException("A working tree is required.");
        if (!Directory.Exists(Root) || new DirectoryInfo(Root).Attributes.HasFlag(FileAttributes.ReparsePoint))
            throw new NotSupportedException("A regular working directory is required.");
        var metadata = Path.Combine(Root, ".git");
        var attributes = new FileInfo(metadata).Attributes;
        if (attributes == (FileAttributes)(-1) || (attributes & FileAttributes.ReparsePoint) != 0 ||
            !string.Equals((attributes & FileAttributes.Directory) != 0 ? metadata : RepositoryLayout.ReadGitFile(metadata),
                repo.GitDirectory, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
            throw new NotSupportedException("The working directory must belong to this repository.");
        GitConfigEntry? Core(string key) =>
            repo.Configuration.LastOrDefault(e => e.Section == "core" && e.Subsection == null && e.Name == key);
        bool Enabled(string key, bool fallback = false) =>
            Core(key) is { } e ? RepositoryLayout.Boolean(e.Value) : fallback;
        if (Enabled("sparsecheckout")) throw new NotSupportedException("Sparse worktrees are unsupported.");
        IgnoreCase = OperatingSystem.IsWindows() || Enabled("ignorecase") || File.Exists(Path.Combine(repo.GitDirectory, "head"));
        FileMode = !OperatingSystem.IsWindows() && Enabled("filemode", true);
        Symlinks = Enabled("symlinks", !OperatingSystem.IsWindows());
    }

    internal string Full(string path) => Path.Combine(Root, path.Replace('/', Path.DirectorySeparatorChar));

    internal DiskKind Kind(string name)
    {
        // Most probes for a nested .git or HEAD are expected misses.
        var attributes = new FileInfo(Full(name)).Attributes;
        if (attributes == (FileAttributes)(-1)) return DiskKind.Missing;
        if ((attributes & FileAttributes.ReparsePoint) != 0) return DiskKind.Link;
        return (attributes & FileAttributes.Directory) != 0 ? DiskKind.Directory : DiskKind.File;
    }

    // A project can track a bare repository as data. Only inspection of
    // indexed content and its attributes may cross that boundary, and only
    // if the enclosing index owns HEAD. Always protect nested worktrees.
    internal bool Nested(string directory, Dictionary<string, GitTreeEntry>? readIndex = null) =>
        Kind(directory + "/.git") != DiskKind.Missing ||
        Kind(directory + "/HEAD") == DiskKind.File && Kind(directory + "/objects") == DiskKind.Directory &&
        Kind(directory + "/refs") == DiskKind.Directory && readIndex?.ContainsKey(directory + "/HEAD") != true;

    // Like Git's index preload, probe disjoint ranges of a large index.
    // Keep path order and all content reads and writes on the caller's thread.
    internal IEnumerable<KeyValuePair<string, GitTreeEntry>> Unmatched(Dictionary<string, GitTreeEntry> files,
        Dictionary<GitTreeEntry, IndexStat>? stats, bool reading, CancellationToken token)
    {
        if (stats == null || stats.Count == 0) return files;
        int workers = Math.Min(Math.Min(Environment.ProcessorCount, 16), files.Count / 1000);
        if (workers < 2)
        {
            string? parent = null;
            return files.Where(file => !Matches(file, ref parent));
        }

        var entries = files.ToArray();
        try
        {
            Parallel.For(0, workers, part =>
            {
                string? parent = null;
                int end = entries.Length * (part + 1) / workers;
                for (int i = entries.Length * part / workers; i < end; i++)
                    if (Matches(entries[i], ref parent)) entries[i] = default;
            });
        }
        catch (AggregateException error)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error.InnerExceptions[0]);
        }
        return entries.Where(file => file.Key != null);

        bool Matches(KeyValuePair<string, GitTreeEntry> file, ref string? parent)
        {
            token.ThrowIfCancellationRequested();
            return stats.TryGetValue(file.Value, out var cached) && cached.Size > 0 &&
                MatchesIndex(file.Key, file.Value, cached, ref parent, reading ? files : null);
        }
    }

    // Only reuse a checked parent for consecutive metadata probes. Content
    // reads and mutations still inspect the entire path independently.
    internal bool MatchesIndex(string name, GitTreeEntry entry, IndexStat cached, ref string? checkedParent,
        Dictionary<string, GitTreeEntry>? readIndex = null)
    {
        int slash = name.LastIndexOf('/');
        if (slash >= 0 && !name.AsSpan(0, slash).SequenceEqual(checkedParent))
        {
            if (!ParentsPresent(name, readIndex)) return false;
            checkedParent = name[..slash];
        }
        var file = new FileInfo(Full(name));
        return file.Exists && (file.Attributes & FileAttributes.ReparsePoint) == 0 &&
            file.Length == cached.Size && file.LastWriteTimeUtc == cached.Modified &&
            // .NET doesn't expose Unix ctime. Treat coarse or backdated
            // timestamps as suspect even outside the index race window.
            cached.Modified.Ticks % TimeSpan.TicksPerSecond != 0 && cached.Modified >= file.CreationTimeUtc &&
            (!FileMode || OperatingSystem.IsWindows() ||
                file.UnixFileMode.HasFlag(UnixFileMode.UserExecute) == (entry.Mode == GitFileMode.Executable));
    }

    // A symlink or file replacing a directory hides the old indexed
    // children. Never follow it to discover what replaced them.
    internal DiskKind Inspect(string name, Dictionary<string, GitTreeEntry>? readIndex = null) =>
        ParentsPresent(name, readIndex) ? Kind(name) : DiskKind.Missing;

    private bool ParentsPresent(string name, Dictionary<string, GitTreeEntry>? readIndex)
    {
        for (int end = name.IndexOf('/'); end > 0; end = name.IndexOf('/', end + 1))
        {
            string parent = name[..end];
            if (Kind(parent) != DiskKind.Directory) return false;
            if (Nested(parent, readIndex)) throw new GitWorktreeConflictException(parent);
        }
        return true;
    }

    internal void CheckParents(string name, bool checkNested = true)
    {
        for (int end = name.IndexOf('/'); end > 0; end = name.IndexOf('/', end + 1))
        {
            string parent = name[..end];
            if (Kind(parent) != DiskKind.Directory || checkNested && Nested(parent))
                throw new IOException("Unsafe or missing working directory.");
        }
    }

    internal void RemoveTracked(string name, DiskKind kind, List<GitPath> changed)
    {
        CheckParents(name);
        if (Kind(name) != kind) throw new GitWorktreeConflictException(name);
        Delete(name, kind);
        changed.Add(new GitPath(name));
    }

    internal void Delete(string name, DiskKind kind)
    {
        string path = Full(name);
        if (kind == DiskKind.Directory || kind == DiskKind.Link && OperatingSystem.IsWindows() &&
            (File.GetAttributes(path) & FileAttributes.Directory) != 0)
            Directory.Delete(path);
        else File.Delete(path);
    }

    internal Dictionary<string, GitTreeEntry> Validate(IEnumerable<GitTreeEntry> files, CancellationToken token)
    {
        var entries = new Dictionary<string, GitTreeEntry>(Comparer);
        var directories = new Dictionary<string, string>(Comparer);
        foreach (var file in files)
        {
            token.ThrowIfCancellationRequested();
            string path = Name(file.Path);
            if (directories.ContainsKey(path) || !entries.TryAdd(path, file))
                throw new InvalidDataException("Colliding checkout paths.");
            for (int end = path.LastIndexOf('/'); end > 0; end = path.LastIndexOf('/', end - 1))
            {
                string parent = path[..end];
                if (entries.ContainsKey(parent)) throw new InvalidDataException("A file blocks a checkout directory.");
                if (directories.TryAdd(parent, parent)) continue;
                if (directories[parent] != parent) throw new InvalidDataException("Colliding checkout directories.");
                break;
            }
            if (file.Mode == GitFileMode.SymbolicLink && Path.GetFileName(path).ToLowerInvariant() is
                ".gitmodules" or ".gitattributes" or ".gitignore")
                throw new InvalidDataException("A Git control file cannot be a symbolic link.");
        }
        return entries;
    }

    internal static string DecodeRules(ReadOnlySpan<byte> bytes, string file)
    {
        try { return Utf8.GetString(bytes).TrimStart('\ufeff'); }
        catch (DecoderFallbackException e) { throw new InvalidDataException($"Invalid UTF-8 in '{file}'.", e); }
    }

    internal static string Name(GitPath raw)
    {
        if (raw.Bytes.Length is 0 or > 32767) throw new InvalidDataException("Unsupported checkout path length.");
        string path;
        try { path = Utf8.GetString(raw.Bytes); }
        catch (DecoderFallbackException e) { throw new NotSupportedException("Checkout paths require UTF-8.", e); }
        foreach (var component in path.Split('/')) ValidateComponent(component, OperatingSystem.IsWindows());
        return path;
    }

    internal static void ValidateComponent(string part, bool windows)
    {
        if (part is "" or "." or ".." || part.AsSpan().ContainsAny('\\', ':', '\0') ||
            part.TrimEnd('.', ' ').ToLowerInvariant() is ".git" or "git~1")
            throw new InvalidDataException("Unsafe checkout path component.");
        if (!windows) return;
        string stem = part.Split('.')[0].TrimEnd(' ').ToUpperInvariant();
        if (part.EndsWith(' ') || part.EndsWith('.') || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ||
            stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            stem.Length == 4 && stem[..3] is "COM" or "LPT" && "123456789¹²³".Contains(stem[3]))
            throw new InvalidDataException("Reserved Windows checkout path.");
    }

    internal static string LinkTarget(Stream stream, string name)
    {
        if (stream.Length is 0 or > 4096) throw new InvalidDataException("Invalid symbolic link length.");
        byte[] bytes = new byte[stream.Length];
        stream.ReadExactly(bytes);
        string target;
        try { target = Utf8.GetString(bytes); }
        catch (DecoderFallbackException e)
        {
            throw new NotSupportedException($"Symbolic link target for '{name}' requires UTF-8.", e);
        }
        int depth = name.Count(c => c == '/');
        bool descending = false;
        foreach (var part in target.Split('/'))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (--depth < 0 || descending) throw new InvalidDataException("Unsafe symbolic link traversal.");
                continue;
            }
            ValidateComponent(part, OperatingSystem.IsWindows());
            descending = true;
        }
        return target;
    }
}
