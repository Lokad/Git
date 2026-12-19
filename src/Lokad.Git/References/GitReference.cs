namespace Lokad.Git;

/// <summary>A resolved reference at the time of a lookup.</summary>
/// <param name="Name">Full reference name, or HEAD.</param>
/// <param name="Id">Direct object ID after following symbolic references, or null for a dangling symbolic reference such as unborn HEAD.</param>
/// <param name="SymbolicTarget">First symbolic target name, if any.</param>
/// <param name="PeeledId">Peeled ID recorded in reference storage, when present.</param>
public sealed record GitReference(string Name, ObjectId? Id, string? SymbolicTarget = null, ObjectId? PeeledId = null)
{
    /// <summary>The stored value for use as a conditional update's expected value.</summary>
    public GitReferenceValue Value => SymbolicTarget is { } target ? new(target) :
        new(Id ?? throw new InvalidOperationException("Missing direct ID."));
}

internal readonly record struct RefName(string Value)
{
    internal bool IsPrivate => !Value.Contains('/') ||
        Value.StartsWith("refs/", StringComparison.Ordinal) && IsPrivateNamespace(Value.AsSpan(5));

    internal static bool IsPrivateNamespace(ReadOnlySpan<char> tail) =>
        tail.StartsWith("worktree/", StringComparison.Ordinal) ||
        tail.StartsWith("bisect/", StringComparison.Ordinal) ||
        tail.StartsWith("rewritten/", StringComparison.Ordinal);

    internal static RefName FromStorage(string name)
    {
        if (!name.StartsWith("refs/", StringComparison.Ordinal) || !IsValid(name))
            throw new InvalidDataException("Invalid stored reference name.");
        return new RefName(name);
    }

    internal static bool IsValid(string name)
    {
        if (name.Length is 0 or > 4096 || name == "@" || name.EndsWith('.') ||
            name.Contains("..", StringComparison.Ordinal) || name.Contains("@{", StringComparison.Ordinal))
            return false;
        foreach (var c in name)
            if (c <= ' ' || c == '\u007f' || "~^:?*[\\".Contains(c))
                return false;
        foreach (var part in name.AsSpan().Split('/'))
        {
            var component = name.AsSpan()[part];
            if (component.IsEmpty || component[0] == '.' || component.EndsWith(".lock", StringComparison.Ordinal))
                return false;
        }
        return true;
    }
}
