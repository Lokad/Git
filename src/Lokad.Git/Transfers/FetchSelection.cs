namespace Lokad.Git;

// Keep refspec and pruning decisions independent of the object transport.
internal sealed class FetchSelection
{
    internal sealed record Target(string Source, ObjectId Id, bool Forced);
    internal Dictionary<string, Target> Destinations { get; } = new(StringComparer.Ordinal);
    internal Dictionary<string, ObjectId> Wants { get; } = new(StringComparer.Ordinal);
    private readonly FetchRefSpec[] _specs;
    private readonly Dictionary<string, ObjectId> _advertised;
    private readonly GitFetchOptions _options;

    // Clone installs its own branch and tag layout after the transfer.
    internal FetchSelection(Dictionary<string, ObjectId> refs, ObjectId? tip, GitFetchOptions options)
    {
        _advertised = refs;
        _options = options;
        _specs = [];
        foreach (var entry in refs) Wants.Add(entry.Key, entry.Value);
        if (tip.HasValue) Wants.Add("HEAD", tip.Value);
    }

    internal FetchSelection(GitRemote remote, GitFetchOptions options, Dictionary<string, ObjectId> advertised,
        ObjectId? head, CancellationToken token)
    {
        _advertised = advertised;
        _options = options;
        if (options.ExactCommit is { } exact)
        {
            Wants.Add(exact.ToString(), exact);
            _specs = [];
            return;
        }
        _specs = (options.RefSpecs ?? remote.FetchRefSpecs).Select(FetchRefSpec.Parse).ToArray();
        if (_specs.Length == 0) _specs = [FetchRefSpec.Parse("HEAD")];
        if (!_specs.Any(s => !s.Negative)) throw new ArgumentException("Expected a positive fetch refspec.");
        foreach (var spec in _specs)
        {
            token.ThrowIfCancellationRequested();
            if (spec.Negative) continue;
            if (spec.Source == "HEAD")
            {
                if (head.HasValue) Select("HEAD", head.Value, spec);
                else if (spec.Destination != null) throw new GitFetchRejectedException("The remote HEAD is unborn.");
            }
            else if (!spec.Source.Contains('*'))
            {
                if (!advertised.TryGetValue(spec.Source, out var id))
                    throw new GitFetchRejectedException("A requested ref is absent from the source.");
                Select(spec.Source, id, spec);
            }
            else
            {
                foreach (var (name, id) in advertised)
                {
                    token.ThrowIfCancellationRequested();
                    if (spec.Matches(name)) Select(name, id, spec);
                }
            }
        }
        if (options.Tags == GitFetchTags.All)
            foreach (var (name, id) in advertised)
                if (name.StartsWith("refs/tags/", StringComparison.Ordinal)) AddTag(name, id);
    }

    internal IEnumerable<KeyValuePair<string, ObjectId>> AutomaticTags(Dictionary<string, GitReference> local)
    {
        if (_options.Tags != GitFetchTags.Auto || _options.ExactCommit.HasValue) yield break;
        foreach (var tag in _advertised)
            if (tag.Key.StartsWith("refs/tags/", StringComparison.Ordinal) && !local.ContainsKey(tag.Key) &&
                !Wants.ContainsKey(tag.Key) && !Excluded(tag.Key))
                yield return tag;
    }

    // Changes in depth or pending auto-tags need a fresh walk.
    // Pruning and FETCH_HEAD still go through normal publication.
    internal bool CanReuseConnectivity(Dictionary<string, GitReference> local) =>
        _options.Depth == null && _options.Deepen == null && !_options.Unshallow && _options.ExactCommit == null &&
        Destinations.Count != 0 && !AutomaticTags(local).Any();

    internal bool Excluded(string name) => _specs.Any(s => s.Negative && s.Matches(name));

    internal bool Stale(string destination)
    {
        if (!_options.Prune || Destinations.ContainsKey(destination)) return false;
        foreach (var spec in _specs)
        {
            string? source = spec.Unmap(destination);
            if (source != null && source != "HEAD" && !Excluded(source) && !_advertised.ContainsKey(source))
                return true;
        }
        return false;
    }

    internal void AddTag(string name, ObjectId id) => Select(name, id, new(name, name, false, false));

    private void Select(string name, ObjectId id, FetchRefSpec spec)
    {
        if (Excluded(name)) return;
        Wants[name] = id;
        if (spec.Map(name) is not { } target) return;
        if (!target.StartsWith("refs/", StringComparison.Ordinal) || !RefName.IsValid(target) ||
            new RefName(target).IsPrivate || target.StartsWith("refs/replace/", StringComparison.Ordinal))
            throw new InvalidDataException("Invalid or unsupported fetch destination.");
        if (Destinations.TryGetValue(target, out var prior) && prior.Source != name)
            throw new GitFetchRejectedException("Two source refs map to the same destination.");
        Destinations[target] = new(name, id, _options.Force || spec.Force || prior?.Forced == true);
    }
}
