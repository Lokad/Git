using System.Text;

namespace Lokad.Git;

/// <summary>Storage and initial branch for a new repository.</summary>
public sealed class RepositoryInitOptions
{
    /// <summary>Create repository metadata directly in the target directory without a worktree.</summary>
    public bool Bare { get; init; }

    /// <summary>Object hash algorithm. Defaults to SHA-1.</summary>
    public GitObjectFormat Format { get; init; } = GitObjectFormat.Sha1;

    /// <summary>Short name of the initial unborn branch. Defaults to main.</summary>
    public string InitialBranch { get; init; } = "main";
}

public sealed partial class Repository
{
    /// <summary>Creates a new repository. The metadata directory must be absent or empty.
    /// Existing working files are preserved. No templates, hooks or user configuration are read.</summary>
    public static Repository Init(string path, RepositoryInitOptions? options = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        options ??= new RepositoryInitOptions();
        if (options.Format is not (GitObjectFormat.Sha1 or GitObjectFormat.Sha256))
            throw new ArgumentOutOfRangeException(nameof(options), "Unknown object format.");
        var branch = options.InitialBranch;
        if (string.IsNullOrEmpty(branch) || branch == "HEAD" || branch.StartsWith('-') ||
            !RefName.IsValid("refs/heads/" + branch))
            throw new ArgumentException("Expected a valid initial branch name.", nameof(options));
        byte[] head = new UTF8Encoding(false, true).GetBytes($"ref: refs/heads/{branch}\n");

        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
        var directory = options.Bare ? root : Path.Combine(root, ".git");
        if (!options.Bare && File.Exists(Path.Combine(root, "HEAD")) &&
            Directory.Exists(Path.Combine(root, "objects")) && Directory.Exists(Path.Combine(root, "refs")))
            throw new IOException("Cannot initialize a working tree inside a bare repository.");
        EnsureDirectory(directory);
        using var config = new GitLockFile(Path.Combine(directory, "config"));
        if (Directory.EnumerateFileSystemEntries(directory).Any(entry => Path.GetFileName(entry) != "config.lock"))
            throw new IOException("Repository metadata directory is not empty.");

        using var pointer = new GitLockFile(Path.Combine(directory, "HEAD"));
        string settings = "[core]\n" +
            (options.Format == GitObjectFormat.Sha256 ? "\trepositoryformatversion = 1\n" : "\trepositoryformatversion = 0\n") +
            (OperatingSystem.IsWindows() ? "\tfilemode = false\n" : "\tfilemode = true\n") +
            (options.Bare ? "\tbare = true\n" : "\tbare = false\n\tlogallrefupdates = true\n") +
            (options.Format == GitObjectFormat.Sha256 ? "[extensions]\n\tobjectformat = sha256\n" : "");
        config.Content.Write(Encoding.UTF8.GetBytes(settings));
        pointer.Content.Write(head);
        config.Prepare();
        pointer.Prepare();
        foreach (var name in new[] { "objects", "objects/pack", "objects/info", "refs", "refs/heads", "refs/tags" })
            EnsureDirectory(Path.Combine(directory, name));

        // HEAD makes the repository discoverable. Publish it last.
        config.Commit(overwrite: false);
        pointer.Commit(overwrite: false);
        return Open(root);
    }

    internal static void EnsureDirectory(string path)
    {
        Directory.CreateDirectory(path);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new NotSupportedException("Repository writes through filesystem links are unsupported.");
    }
}
