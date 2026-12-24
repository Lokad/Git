using System.Text;

namespace Lokad.Git;

// Ordinary stars stop at a separator. A whole component of two or more stars can consume
// any number of directories and trailing /** requires a descendant.
internal sealed class WorktreePattern
{
    private readonly byte[][] _parts;
    private readonly bool _basename;
    private readonly bool _directory;
    private readonly bool _ignoreCase;

    internal WorktreePattern(string pattern, bool ignoreCase)
    {
        _ignoreCase = ignoreCase;
        _directory = pattern.EndsWith('/');
        if (_directory) pattern = pattern[..^1];
        _basename = !pattern.Contains('/');
        if (pattern.StartsWith('/')) pattern = pattern[1..];
        if (ignoreCase) pattern = pattern.ToLowerInvariant();
        _parts = pattern.Split('/').Select(part =>
            Encoding.UTF8.GetBytes(part.Length > 2 && !part.AsSpan().ContainsAnyExcept('*') ? "**" : part)).ToArray();
    }

    internal bool Matches(string path, bool directory, CancellationToken token)
    {
        if (_directory && !directory) return false;
        if (_ignoreCase) path = path.ToLowerInvariant();
        if (_basename) return ByteGlob.Matches(Encoding.UTF8.GetBytes(path[(path.LastIndexOf('/') + 1)..]), _parts[0], token);
        var names = path.Split('/');
        int p = 0, n = 0, star = -1, restart = 0;
        while (n < names.Length)
        {
            token.ThrowIfCancellationRequested();
            if (p < _parts.Length && _parts[p].AsSpan().SequenceEqual("**"u8))
            {
                if (++p == _parts.Length) return true;
                star = p;
                restart = n;
            }
            else if (p < _parts.Length && ByteGlob.Matches(Encoding.UTF8.GetBytes(names[n]), _parts[p], token))
            {
                n++;
                p++;
            }
            else if (star >= 0)
            {
                p = star;
                n = ++restart;
            }
            else return false;
        }
        return p == _parts.Length;
    }
}
