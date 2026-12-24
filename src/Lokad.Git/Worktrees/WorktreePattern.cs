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
        string[] parts = pattern.Split('/');
        _parts = new byte[parts.Length][];
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i];
            // An unpaired escape belongs to the separator, not the name.
            if (i + 1 < parts.Length && ((part.Length - part.AsSpan().TrimEnd('\\').Length) & 1) != 0)
                part = part[..^1];
            _parts[i] = Encoding.UTF8.GetBytes(part.Length > 2 && !part.AsSpan().ContainsAnyExcept('*') ? "**" : part);
        }
    }

    internal bool Matches(string path, bool directory, CancellationToken token)
    {
        if (_directory && !directory) return false;
        if (_basename) return ByteGlob.Matches(Encoding.UTF8.GetBytes(path[(path.LastIndexOf('/') + 1)..]), _parts[0], token, _ignoreCase);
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
            else if (p < _parts.Length && ByteGlob.Matches(Encoding.UTF8.GetBytes(names[n]), _parts[p], token, _ignoreCase))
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
