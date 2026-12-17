namespace Lokad.Git;

public sealed partial class Repository
{
    /// <summary>Looks up a configured remote locally. Returns null for an unknown name.</summary>
    public GitRemote? FindRemote(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        var config = Configuration;
        var entries = config.Where(e => e.Section == "remote" && e.Subsection == name).ToArray();
        return entries.Length == 0 ? null : ReadRemote(name, entries, UrlRules(config));
    }

    /// <summary>Enumerates configured remotes in ordinal name order without contacting them.</summary>
    public IEnumerable<GitRemote> EnumerateRemotes()
    {
        var config = Configuration;
        var rules = UrlRules(config);
        foreach (var group in config.Where(e => e.Section == "remote" && e.Subsection is not null)
                     .GroupBy(e => e.Subsection!).OrderBy(g => g.Key, StringComparer.Ordinal))
            yield return ReadRemote(group.Key, group, rules);
    }

    private static string RequiredValue(GitConfigEntry entry) =>
        entry.Value ?? throw new InvalidDataException("A configuration setting requires a value.");

    private static (string Prefix, string Base)[] UrlRules(IReadOnlyList<GitConfigEntry> config)
    {
        // Git breaks equal-length ties by the order of the rewrite bases.
        return config.Where(e => e is { Section: "url", Name: "insteadof", Subsection: not null })
            .GroupBy(e => e.Subsection!)
            .SelectMany(group => group.Select(entry => (Prefix: RequiredValue(entry), Base: group.Key)))
            .OrderByDescending(rule => rule.Prefix.Length).ToArray();
    }

    private static GitRemote ReadRemote(string name, IEnumerable<GitConfigEntry> entries,
        (string Prefix, string Base)[] rules)
    {
        List<string> stored = [], fetch = [], effective = [];
        int start = 0;
        foreach (var entry in entries)
        {
            if (entry.Name == "url")
            {
                stored.Add(RequiredValue(entry));
                if (stored[^1].Length == 0) start = stored.Count;
            }
            if (entry.Name == "fetch") fetch.Add(RequiredValue(entry));
        }

        // Repeating a short prefix can expand a small configuration many times over.
        int remaining = 4 * 1024 * 1024;
        if (start == stored.Count) AddUrl(name);
        for (int i = start; i < stored.Count; i++) AddUrl(stored[i]);
        return new GitRemote(name, stored, effective, fetch);

        void AddUrl(string url)
        {
            foreach (var rule in rules)
            {
                if (!url.StartsWith(rule.Prefix, StringComparison.Ordinal)) continue;
                if (rule.Base.Length + url.Length - rule.Prefix.Length > remaining)
                    throw new InvalidDataException("Expanded remote URLs exceed the supported size.");
                url = string.Concat(rule.Base, url.AsSpan(rule.Prefix.Length));
                break;
            }
            if (url.Length > remaining)
                throw new InvalidDataException("Expanded remote URLs exceed the supported size.");
            remaining -= url.Length;
            effective.Add(url);
        }
    }
}
