namespace Lokad.Git;

internal static class TextMerge
{
    // Cluster overlapping base ranges, including insertions at the same
    // boundary. Compare the rendered sides of each cluster so identical
    // changes are applied once even when their edit scripts differ.
    internal static (byte[] Bytes, bool Conflict) Combine(byte[] original, byte[] ours, byte[] theirs,
        CancellationToken token, bool union = false)
    {
        var basis = new TextLines(original, token);
        var left = new TextLines(ours, token);
        var right = new TextLines(theirs, token);
        var a = basis.Changes(left, token);
        var b = basis.Changes(right, token);
        using var output = new MemoryStream();
        int i = 0, j = 0, position = 0;
        bool conflict = false;
        while (i < a.Count || j < b.Count)
        {
            token.ThrowIfCancellationRequested();
            int start = Math.Min(i == a.Count ? int.MaxValue : a[i].Start, j == b.Count ? int.MaxValue : b[j].Start);
            int end = start, leftStart = i, rightStart = j;
            while (true)
            {
                if (i < a.Count && a[i].Start <= end) end = Math.Max(end, a[i++].End);
                else if (j < b.Count && b[j].Start <= end) end = Math.Max(end, b[j++].End);
                else break;
            }
            Append(basis.Range(position, start));
            if (i == leftStart) Append(Side(right, b, rightStart, j, start, end));
            else if (j == rightStart) Append(Side(left, a, leftStart, i, start, end));
            else
            {
                var oursChunk = Side(left, a, leftStart, i, start, end);
                var theirsChunk = Side(right, b, rightStart, j, start, end);
                if (oursChunk.SequenceEqual(theirsChunk)) Append(oursChunk);
                else if (union)
                {
                    if (theirsChunk.IsEmpty) Append(oursChunk);
                    else
                    {
                        Section(oursChunk);
                        Append(theirsChunk);
                    }
                }
                else
                {
                    conflict = true;
                    Append("<<<<<<< HEAD\n"u8);
                    Section(oursChunk);
                    Append("=======\n"u8);
                    Section(theirsChunk);
                    Append(">>>>>>> incoming\n"u8);
                }
            }
            position = end;
        }
        Append(basis.Range(position, basis.Count));
        return (output.ToArray(), conflict);

        static ReadOnlySpan<byte> Side(TextLines lines, List<TextEdit> edits, int from, int to, int start, int end)
        {
            var first = edits[from];
            var last = edits[to - 1];
            return lines.Range(first.NewStart - (first.Start - start), last.NewEnd + (end - last.End));
        }

        void Section(ReadOnlySpan<byte> bytes)
        {
            Append(bytes);
            if (!bytes.IsEmpty && bytes[^1] != '\n') Append("\n"u8);
        }

        void Append(ReadOnlySpan<byte> bytes)
        {
            if (output.Length + bytes.Length > TextLines.Limit) throw new NotSupportedException("Merged text exceeds 64 MiB.");
            output.Write(bytes);
        }
    }
}
