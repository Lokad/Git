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

    // VisitObjects uses a stack and deduplicates by ID. Start with the
    // selected HEAD so older tag snapshots cannot fill the subtree cache first.
    internal IEnumerable<ObjectId> WalkRoots(ObjectId? head) =>
        head is { } tip && Wants.ContainsValue(tip) ? Wants.Values.Append(tip) : Wants.Values;

    internal readonly record struct AutoTag(string Name, ObjectId Id, ObjectId Target);
    internal List<AutoTag> PendingTags { get; } = [];

    internal void FindTags(Dictionary<string, GitReference> local, Func<string, ObjectId, ObjectId> peel,
        CancellationToken token)
    {
        if (_options.Tags != GitFetchTags.Auto || _options.ExactCommit.HasValue) return;
        foreach (var (name, id) in _advertised)
        {
            token.ThrowIfCancellationRequested();
            if (name.StartsWith("refs/tags/", StringComparison.Ordinal) && !local.ContainsKey(name) &&
                !Wants.ContainsKey(name) && !Excluded(name))
                PendingTags.Add(new(name, id, peel(name, id)));
        }
    }

    internal IEnumerable<ObjectId> FollowTags(Dictionary<ObjectId, GitObjectKind> reachable)
    {
        foreach (var tag in PendingTags)
        {
            if (!reachable.ContainsKey(tag.Target)) continue;
            AddTag(tag.Name, tag.Id);
            yield return tag.Id;
        }
    }

    internal bool CanReuseConnectivity =>
        _options.Depth == null && _options.Deepen == null && !_options.Unshallow && _options.ExactCommit == null &&
        Wants.Count != 0;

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

    private void AddTag(string name, ObjectId id) => Select(name, id, new(name, name, false, false));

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
