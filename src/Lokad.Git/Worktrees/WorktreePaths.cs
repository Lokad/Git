using System.Text;

namespace Lokad.Git;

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
        if (!File.Exists(metadata) && !Directory.Exists(metadata) || new FileInfo(metadata).LinkTarget != null ||
            !string.Equals(Repository.Open(Root).GitDirectory, repo.GitDirectory,
                OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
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
        string target = Utf8.GetString(bytes);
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
