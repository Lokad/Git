using System.Text;

namespace Lokad.Git;

public sealed partial class Repository
{
    private const string TagPrefix = "refs/tags/";

    /// <summary>
    /// Lists tag refs in name order. Patterns are case-sensitive shell globs on the UTF-8 bytes
    /// after refs/tags/. Any matching pattern suffices. Null or empty patterns select all tags.
    /// Specify a commit in mergedInto to include only tags whose peeled commits it reaches.
    /// </summary>
    public IEnumerable<GitReference> EnumerateTags(IEnumerable<string>? patterns = null, ObjectId? mergedInto = null,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var filters = new List<byte[]>();
        if (patterns is not null)
        {
            foreach (var pattern in patterns)
            {
                cancellationToken.ThrowIfCancellationRequested();
                filters.Add(Encoding.UTF8.GetBytes(pattern));
            }
        }

        var candidates = new List<(GitReference Tag, ObjectId Commit)>();
        var missing = new HashSet<ObjectId>();
        using var cursor = mergedInto.HasValue ? new PackStore.Cursor(_packs) : null;
        foreach (var tag in _refs.Enumerate(cancellationToken, tagsOnly: true))
        {
            if (tag.Id is not { } id || !tag.Name.StartsWith(TagPrefix, StringComparison.Ordinal))
                continue;
            if (filters.Count > 0)
            {
                var name = Encoding.UTF8.GetBytes(tag.Name[TagPrefix.Length..]);
                if (!filters.Exists(pattern => TagGlob.Matches(name, pattern, cancellationToken)))
                    continue;
            }
            if (!mergedInto.HasValue)
            {
                yield return tag;
                continue;
            }
            var target = PeelWithInfo(id, null, cancellationToken, cursor!);
            if (target.Kind == GitObjectKind.Commit)
            {
                candidates.Add((tag, target.Id));
                missing.Add(target.Id);
            }
        }

        if (!mergedInto.HasValue)
            yield break;
        // A single walk covers every candidate, including multiple tags on one commit.
        // Stop once all matches are proven, even if an older parent might be shallow.
        foreach (var commit in WalkHistory(mergedInto.Value, cancellationToken: cancellationToken))
        {
            missing.Remove(commit.Id);
            if (missing.Count == 0)
                break;
        }
        foreach (var candidate in candidates)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!missing.Contains(candidate.Commit))
                yield return candidate.Tag;
        }
    }

    /// <summary>
    /// Returns the closest reachable short tag name, or null when no tag is reachable.
    /// Like git describe --tags --abbrev=0, considers the first ten tagged commits and
    /// prefers newer annotations over lightweight tags on the same commit.
    /// </summary>
    public string? DescribeTag(ObjectId commit, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var tags = new Dictionary<ObjectId, TagName>();
        using (var cursor = new PackStore.Cursor(_packs))
        foreach (var reference in EnumerateTags(cancellationToken: cancellationToken))
        {
            var target = PeelWithInfo(reference.Id!.Value, null, cancellationToken, cursor);
            if (target.Kind != GitObjectKind.Commit)
                continue;
            long? date = target.Tag is null ? null : target.Tag.Tagger?.When.ToUnixTimeSeconds() ?? 0;
            if (!tags.TryGetValue(target.Id, out var current) || Nullable.Compare(date, current.Date) > 0)
                tags[target.Id] = new TagName(reference.Name[TagPrefix.Length..], target.Tag?.Name, date);
        }

        if (tags.Count == 0)
        {
            ReadCommit(commit, cancellationToken);
            return null;
        }

        // A tag's distance is the number of visited commits outside its ancestry.
        // Count the complementary set for all candidates at once. Propagate marks
        // in discovery order: Git does not revisit an ancestor that clock skew
        // caused it to visit before a descendant, and stops at the eleventh tag.
        const int maxCandidates = 10;
        var candidates = new List<TagName>(maxCandidates);
        var marks = new Dictionary<ObjectId, int>();
        var counts = new int[maxCandidates];
        bool linear = true;
        var boundaries = _refs.ReadShallow(cancellationToken);
        foreach (var item in WalkByTime(commit, null, null, cancellationToken, boundaries))
        {
            marks.Remove(item.Id, out int mask);
            if (tags.TryGetValue(item.Id, out var tag))
            {
                // After a merge distances matter only if another tag could
                // win. Preserve the incomplete-history check in shallow repos.
                if (linear || (tags.Count == 1 && boundaries.Count == 0))
                    return tag.ShortName();
                if (candidates.Count == maxCandidates)
                    break;
                mask |= 1 << candidates.Count;
                candidates.Add(tag);
            }
            linear &= item.Parents.Count <= 1;
            if (mask == 0)
                continue;
            for (int i = 0; i < candidates.Count; i++)
                counts[i] += (mask >> i) & 1;
            foreach (var parent in item.Parents)
            {
                cancellationToken.ThrowIfCancellationRequested();
                marks[parent] = marks.GetValueOrDefault(parent) | mask;
            }
        }
        // Discovery order breaks equal-distance ties.
        return candidates.Count == 0 ? null : candidates[Array.IndexOf(counts, counts.Max())].ShortName();
    }

    private readonly record struct TagName(string Name, string? EmbeddedName, long? Date)
    {
        internal string ShortName()
        {
            // Git forces a long description for an externally renamed annotation.
            if (EmbeddedName is not null && EmbeddedName != Name)
                throw new NotSupportedException("The selected ref differs from the name in its tag object.");
            return Name;
        }
    }
}

// Git tag globs match bytes, including '/' in nested tag names. Keep the last
// star as a restart point instead of recursively trying every possible split.
internal static class TagGlob
{
    internal static bool Matches(ReadOnlySpan<byte> name, ReadOnlySpan<byte> pattern, CancellationToken token)
    {
        int n = 0, p = 0, star = -1, restart = 0;
        while (n < name.Length)
        {
            token.ThrowIfCancellationRequested();
            if (p < pattern.Length && pattern[p] == '*')
            {
                star = ++p;
                restart = n;
            }
            else if (p < pattern.Length && MatchesByte(name[n], pattern, ref p))
                n++;
            else if (star >= 0)
            {
                p = star;
                n = ++restart;
            }
            else
                return false;
        }
        return !pattern[p..].ContainsAnyExcept((byte)'*');
    }

    private static bool MatchesByte(byte value, ReadOnlySpan<byte> pattern, ref int index)
    {
        byte c = pattern[index++];
        if (c == '?')
            return true;
        if (c == '\\')
            return index < pattern.Length && pattern[index++] == value;
        if (c != '[')
            return c == value;

        bool negate = index < pattern.Length && pattern[index] is (byte)'!' or (byte)'^';
        if (negate)
            index++;
        bool matched = false;
        int start = index;
        while (index < pattern.Length)
        {
            if (index > start && pattern[index] == ']')
            {
                index++;
                return matched != negate;
            }
            if (pattern[index..].StartsWith("[:"u8))
            {
                int end = pattern[(index + 2)..].IndexOf(":]"u8);
                if (end < 0)
                    return false;
                matched |= InClass(value, pattern.Slice(index + 2, end));
                index += end + 4;
                continue;
            }
            byte lower = NextLiteral(pattern, ref index);
            if (index + 1 < pattern.Length && pattern[index] == '-' && pattern[index + 1] != ']')
            {
                index++;
                byte upper = NextLiteral(pattern, ref index);
                matched |= value >= lower && value <= upper;
            }
            else
                matched |= value == lower;
        }
        return false;
    }

    private static byte NextLiteral(ReadOnlySpan<byte> pattern, ref int index)
    {
        if (pattern[index] == '\\' && index + 1 < pattern.Length)
            index++;
        return pattern[index++];
    }

    private static bool InClass(byte value, ReadOnlySpan<byte> name) => Encoding.ASCII.GetString(name) switch
    {
        "alnum" => char.IsAsciiLetterOrDigit((char)value),
        "alpha" => char.IsAsciiLetter((char)value),
        "blank" => value is 9 or 32,
        "cntrl" => value is < 32 or 127,
        "digit" => char.IsAsciiDigit((char)value),
        "graph" => value is > 32 and < 127,
        "lower" => char.IsAsciiLetterLower((char)value),
        "print" => value is >= 32 and < 127,
        "punct" => value is > 32 and < 127 && !char.IsAsciiLetterOrDigit((char)value),
        "space" => value is 32 or >= 9 and <= 13,
        "upper" => char.IsAsciiLetterUpper((char)value),
        "xdigit" => char.IsAsciiHexDigit((char)value),
        _ => throw new NotSupportedException("Unknown tag pattern character class.")
    };
}
