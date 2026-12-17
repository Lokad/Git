namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Replaces all local values of one key in the common config.
    /// An empty list removes the key. A null element writes a valueless setting.
    /// User config, included files and per-worktree config are never edited.</summary>
    public void SetConfigValues(string section, string? subsection, string name, IReadOnlyList<string?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        GitConfigEdit.ValidateKey(section, subsection, name);
        section = section.ToLowerInvariant();
        name = name.ToLowerInvariant();
        if (section is "extensions" or "include" or "includeif" ||
            section == "core" && name is "repositoryformatversion" or "worktree" or "bare" ||
            section == "remote" && name == "promisor")
            throw new NotSupportedException("Editing repository layout, include or storage settings is unsupported.");
        EditConfig(edit =>
        {
            edit.Remove(e => e.Section == section && e.Subsection == subsection && e.Name == name);
            foreach (var value in values)
                edit.Add(new GitConfigEntry(section, subsection, name, value));
        });
    }

    private void EditConfig(Action<GitConfigEdit> change)
    {
        var path = Path.Combine(CommonDirectory, "config");
        if (new FileInfo(path).LinkTarget != null)
            throw new NotSupportedException("Editing a linked config file is unsupported.");
        using var file = new GitLockFile(path, preservePermissions: true);
        var edit = new GitConfigEdit(path);
        change(edit);
        file.Content.Write(edit.Encode());
        file.Prepare();
        var next = _layout.PreviewConfig(file.Path);
        _layout.PublishConfig(() => file.Commit(overwrite: true), next);
    }
}
