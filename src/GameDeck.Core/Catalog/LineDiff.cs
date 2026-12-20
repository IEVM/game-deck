namespace GameDeck.Core.Catalog;

/// <summary>
/// Which lines of a text were kept, removed or added, read as the longest common
/// subsequence of the two texts' lines, so as few lines as can be are marked changed.
/// </summary>
public static class LineDiff
{
    /// <summary>
    /// The most pairs of lines it compares, after the lines both texts start and end with:
    /// 4 MiB of work. Past that, the lines between are taken as all removed, then all added.
    /// </summary>
    public const int MaxComparisons = 1 << 20;

    /// <summary>Each line of both texts in order: the ones kept, and the removed ones before the added ones that take their place.</summary>
    public static IReadOnlyList<DiffLine> Compare(string before, string after)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);

        var old = Lines(before);
        var @new = Lines(after);

        var start = 0;
        while (start < old.Length && start < @new.Length && old[start] == @new[start])
        {
            start++;
        }

        var oldEnd = old.Length;
        var newEnd = @new.Length;
        while (oldEnd > start && newEnd > start && old[oldEnd - 1] == @new[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        var lines = new List<DiffLine>(Math.Max(old.Length, @new.Length));
        for (var line = 0; line < start; line++)
        {
            lines.Add(new DiffLine(DiffKind.Kept, old[line], line + 1, line + 1));
        }

        Between(old.AsSpan(start, oldEnd - start), @new.AsSpan(start, newEnd - start), start, lines);

        for (var line = 0; line < old.Length - oldEnd; line++)
        {
            lines.Add(new DiffLine(DiffKind.Kept, old[oldEnd + line], oldEnd + line + 1, newEnd + line + 1));
        }

        return lines;
    }

    /// <summary>
    /// The changed lines with up to <paramref name="context"/> kept lines on each side, in
    /// hunks; changes closer than twice that share one. Each hunk says how many kept lines
    /// before it were left out; those after the last change come as a last hunk with no lines.
    /// </summary>
    public static IReadOnlyList<DiffHunk> Hunks(IReadOnlyList<DiffLine> lines, int context)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentOutOfRangeException.ThrowIfNegative(context);

        var hunks = new List<DiffHunk>();
        var shown = 0;
        var change = Next(lines, 0);
        while (change < lines.Count)
        {
            // A hunk runs on over kept lines few enough to show whole between two changes.
            var first = Math.Max(shown, change - context);
            var end = Changes(lines, change);
            var next = Next(lines, end);
            while (next < lines.Count && next - end <= 2 * context)
            {
                end = Changes(lines, next);
                next = Next(lines, end);
            }

            var last = Math.Min(lines.Count, end + context);
            hunks.Add(new DiffHunk(first - shown, [.. lines.Skip(first).Take(last - first)]));
            shown = last;
            change = next;
        }

        if (shown < lines.Count)
        {
            hunks.Add(new DiffHunk(lines.Count - shown, []));
        }

        return hunks;
    }

    // The lines between the ones both texts start and end with, from their longest common subsequence.
    private static void Between(ReadOnlySpan<string> old, ReadOnlySpan<string> @new, int offset, List<DiffLine> lines)
    {
        var oldLine = offset;
        var newLine = offset;
        if ((long)old.Length * @new.Length > MaxComparisons)
        {
            foreach (var text in old)
            {
                lines.Add(new DiffLine(DiffKind.Removed, text, ++oldLine, null));
            }

            foreach (var text in @new)
            {
                lines.Add(new DiffLine(DiffKind.Added, text, null, ++newLine));
            }

            return;
        }

        // common[i, j]: the length of the longest common subsequence of old[i..] and new[j..].
        var width = @new.Length + 1;
        var common = new int[(old.Length + 1) * width];
        for (var i = old.Length - 1; i >= 0; i--)
        {
            for (var j = @new.Length - 1; j >= 0; j--)
            {
                common[(i * width) + j] = old[i] == @new[j]
                    ? common[((i + 1) * width) + j + 1] + 1
                    : Math.Max(common[((i + 1) * width) + j], common[(i * width) + j + 1]);
            }
        }

        var o = 0;
        var n = 0;
        while (o < old.Length || n < @new.Length)
        {
            if (o < old.Length && n < @new.Length && old[o] == @new[n])
            {
                lines.Add(new DiffLine(DiffKind.Kept, old[o++], ++oldLine, ++newLine));
                n++;
            }
            else if (n == @new.Length || (o < old.Length && common[((o + 1) * width) + n] >= common[(o * width) + n + 1]))
            {
                lines.Add(new DiffLine(DiffKind.Removed, old[o++], ++oldLine, null));
            }
            else
            {
                lines.Add(new DiffLine(DiffKind.Added, @new[n++], null, ++newLine));
            }
        }
    }

    // The text's lines, without their line breaks; none for an empty text.
    private static string[] Lines(string text)
    {
        if (text.Length == 0)
        {
            return [];
        }

        var lines = text.Split('\n');
        var count = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        var trimmed = new string[count];
        for (var line = 0; line < count; line++)
        {
            trimmed[line] = lines[line].TrimEnd('\r');
        }

        return trimmed;
    }

    // The first changed line from there; the count if there is none.
    private static int Next(IReadOnlyList<DiffLine> lines, int from)
    {
        while (from < lines.Count && lines[from].Kind == DiffKind.Kept)
        {
            from++;
        }

        return from;
    }

    // The end of the changed lines that start there.
    private static int Changes(IReadOnlyList<DiffLine> lines, int from)
    {
        while (from < lines.Count && lines[from].Kind != DiffKind.Kept)
        {
            from++;
        }

        return from;
    }
}

/// <summary>Whether a line was kept, or is only in the text before or after.</summary>
public enum DiffKind
{
    Kept,
    Removed,
    Added,
}

/// <summary>A line of a diff, with its number in the text before and in the text after, where it is in them.</summary>
public sealed record DiffLine(DiffKind Kind, string Text, int? Before, int? After);

/// <summary>Changed lines with kept ones around them, after <paramref name="Skipped"/> kept lines left out.</summary>
public sealed record DiffHunk(int Skipped, IReadOnlyList<DiffLine> Lines);
