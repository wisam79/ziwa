using System.Collections.Immutable;
using System.Globalization;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Application.Interaction;

/// <summary>Edits UTF-16 ranges without splitting a text element (including CRLF).</summary>
public static class TextRunEditing
{
    private static readonly TextStyleRun Empty = new(0, 0);

    public static ImmutableArray<TextStyleRun> Rebase(
        string before, string after, ImmutableArray<TextStyleRun> runs, int? editStart = null)
    {
        if (runs.IsDefaultOrEmpty || before == after)
        {
            return runs;
        }

        if (after.Length == 0 || before.Length == 0)
        {
            return default;
        }

        var source = new Boundaries(before);
        var target = new Boundaries(after);
        var changes = FindChanges(before, after, source, target, editStart);
        var mapped = ImmutableArray.CreateBuilder<TextStyleRun>(runs.Length);
        foreach (var run in runs)
        {
            var (start, end) = source.Range(run.StartIndex, run.Length);
            if (end <= start)
            {
                continue;
            }

            int left = Map(start, changes, isStart: true);
            int right = Map(end, changes, isStart: false);
            if (right > left)
            {
                mapped.Add(run with { StartIndex = left, Length = right - left });
            }
        }

        return Normalize(target, mapped.ToImmutable());
    }

    public static ImmutableArray<TextStyleRun> Patch(TextNode node, int start, int length, TextStyleRun? patch)
    {
        var boundaries = new Boundaries(node.Text);
        var (left, right) = boundaries.Range(start, length);
        if (right <= left)
        {
            return node.StyleRuns;
        }

        if (patch is not null)
        {
            patch = patch with
            {
                FontSizePt = patch.FontSizePt is { } fs && double.IsFinite(fs) ? Math.Clamp(fs, 6.0, 240.0) : null,
                FontWeight = patch.FontWeight is { } fw ? TextFontWeight.Clamp(fw) : null,
                FontFamily = string.IsNullOrWhiteSpace(patch.FontFamily) ? null : patch.FontFamily.Trim(),
            };
        }

        return Normalize(boundaries, node.StyleRuns, left, right, patch);
    }

    public static TextStyleRun? ResolveAt(TextNode node, int start)
    {
        if (node.StyleRuns.IsDefaultOrEmpty || (uint)start >= (uint)node.Text.Length) { return null; }
        var boundaries = new Boundaries(node.Text);
        var (left, right) = boundaries.Range(start, 1);
        foreach (var (from, to, style) in Segments(boundaries, node.StyleRuns, left, right))
        {
            if (from == left) { return style == Empty ? null : style with { StartIndex = from, Length = to - from }; }
        }
        return null;
    }

    public static bool? State(TextNode node, int start, int length, string action) =>
        Inspect(node, start, length).State(action);

    public readonly record struct SelectionFormat(string? Family, double? SizePt, bool? Bold,
        bool? Italic, bool? Underline, bool? Strike, bool? Highlight)
    {
        public bool? State(string action) => action.ToLowerInvariant() switch
        {
            "bold" => Bold,
            "italic" => Italic,
            "underline" => Underline,
            "strike" or "strikethrough" => Strike,
            "highlight" => Highlight,
            _ => false,
        };
    }

    // Resolve all controls together. A null field denotes a mixed selection, not a false toggle.
    public static SelectionFormat Inspect(TextNode node, int start, int length)
    {
        SelectionFormat Resolve(TextStyleRun style) => new(style.FontFamily ?? node.FontFamily,
            style.FontSizePt ?? node.FontSizePt, (style.FontWeight ?? node.FontWeight) >= 600,
            style.IsItalic ?? node.IsItalic, style.IsUnderline ?? node.IsUnderline,
            style.IsStrikethrough ?? node.IsStrikethrough, style.HighlightColor is { A: > 0 });

        if (node.StyleRuns.IsDefaultOrEmpty || length <= 0) { return Resolve(Empty); }
        var boundaries = new Boundaries(node.Text);
        var (left, right) = boundaries.Range(start, length);
        SelectionFormat? result = null;
        foreach (var (from, to, style) in Segments(boundaries, node.StyleRuns, left, right))
        {
            if (from >= right) { break; }
            if (to <= left) { continue; }
            var next = Resolve(style);
            result = result is not { } previous ? next : new SelectionFormat(
                previous.Family == next.Family ? next.Family : null,
                previous.SizePt == next.SizePt ? next.SizePt : null,
                previous.Bold == next.Bold ? next.Bold : null,
                previous.Italic == next.Italic ? next.Italic : null,
                previous.Underline == next.Underline ? next.Underline : null,
                previous.Strike == next.Strike ? next.Strike : null,
                previous.Highlight == next.Highlight ? next.Highlight : null);
        }
        return result ?? Resolve(Empty);
    }

    private static TextStyleRun Merge(TextStyleRun style, TextStyleRun overlay) => style with
    {
        FontFamily = overlay.FontFamily ?? style.FontFamily,
        FontSizePt = overlay.FontSizePt ?? style.FontSizePt,
        FontWeight = overlay.FontWeight ?? style.FontWeight,
        Color = overlay.Color ?? style.Color,
        IsItalic = overlay.IsItalic ?? style.IsItalic,
        IsUnderline = overlay.IsUnderline ?? style.IsUnderline,
        IsStrikethrough = overlay.IsStrikethrough ?? style.IsStrikethrough,
        HighlightColor = overlay.HighlightColor is { A: 0 } ? null : overlay.HighlightColor ?? style.HighlightColor,
    };

    private static ImmutableArray<TextStyleRun> Normalize(
        Boundaries boundaries, ImmutableArray<TextStyleRun> runs, int left = 0, int right = 0, TextStyleRun? patch = null)
    {
        var result = ImmutableArray.CreateBuilder<TextStyleRun>();
        var previous = Empty;
        foreach (var (from, to, current) in Segments(boundaries, runs, left, right))
        {
            var style = current;
            if (from >= left && to <= right)
            {
                style = patch is null ? Empty : Merge(current, patch);
            }

            if (style != Empty)
            {
                if (previous == style)
                {
                    result[^1] = result[^1] with { Length = to - result[^1].StartIndex };
                }
                else
                {
                    result.Add(style with { StartIndex = from, Length = to - from });
                }
            }

            previous = style;
        }

        return result.Count == 0 ? default : result.ToImmutable();
    }

    // Legacy runs can overlap. Apply active overrides in document order, not start order.
    private static IEnumerable<(int From, int To, TextStyleRun Style)> Segments(
        Boundaries boundaries, ImmutableArray<TextStyleRun> runs, int left, int right)
    {
        var events = new List<(int Position, int Index)> { (left, -1), (right, -1), (boundaries.Length, -1) };
        for (int i = 0; !runs.IsDefault && i < runs.Length; i++)
        {
            var (start, end) = boundaries.Range(runs[i].StartIndex, runs[i].Length);
            if (end > start)
            {
                events.Add((start, i));
                events.Add((end, i));
            }
        }

        events.Sort();
        var active = new SortedSet<int>();
        int from = 0;
        foreach (var (to, index) in events)
        {
            if (to > from)
            {
                var style = Empty;
                foreach (int i in active)
                {
                    style = Merge(style, runs[i]);
                }

                yield return (from, to, style);
                from = to;
            }

            if (index >= 0 && !active.Add(index))
            {
                active.Remove(index);
            }
        }
    }

    private sealed class Boundaries(string text)
    {
        private readonly int[] _starts = StringInfo.ParseCombiningCharacters(text);
        public int Length { get; } = text.Length;

        public (int Start, int End) Range(int start, int length)
        {
            int left = Math.Clamp(start, 0, Length);
            int right = (int)Math.Clamp((long)start + length, left, Length);
            return right <= left ? (left, left) : (Floor(left), Ceiling(right));
        }

        public int Floor(int offset)
        {
            int i = Array.BinarySearch(_starts, offset);
            return i >= 0 || offset == Length ? offset : _starts[~i - 1];
        }

        public int Ceiling(int offset)
        {
            int i = Array.BinarySearch(_starts, offset);
            return i >= 0 ? offset : ~i == _starts.Length ? Length : _starts[~i];
        }
    }

    private readonly record struct Change(int Start, int End, int NewStart, int NewEnd);

    private static List<Change> FindChanges(
        string before, string after, Boundaries source, Boundaries target, int? editStart)
    {
        int prefix = before.AsSpan().CommonPrefixLength(after);
        if (editStart is >= 0)
        {
            prefix = Math.Min(prefix, editStart.Value);
        }

        prefix = Math.Min(source.Floor(prefix), target.Floor(prefix));
        int oldEnd = before.Length;
        int newEnd = after.Length;
        while (oldEnd > prefix && newEnd > prefix && before[oldEnd - 1] == after[newEnd - 1])
        {
            oldEnd--;
            newEnd--;
        }

        int adjustment = Math.Max(source.Ceiling(oldEnd) - oldEnd, target.Ceiling(newEnd) - newEnd);
        oldEnd += adjustment;
        newEnd += adjustment;

        // Converting visual lines can replace several whitespace gaps and normalize hard breaks
        // at once. Match the unchanged characters in order, including repeated words.
        var changes = new List<Change>();
        int i = prefix;
        int j = prefix;
        while (i < oldEnd || j < newEnd)
        {
            if (i < oldEnd && j < newEnd && before[i] == after[j])
            {
                i++;
                j++;
                continue;
            }

            int oldStart = i;
            int newStart = j;
            while (i < oldEnd && char.IsWhiteSpace(before[i])) { i++; }
            while (j < newEnd && char.IsWhiteSpace(after[j])) { j++; }
            if (i == oldStart && j == newStart)
            {
                return MatchInterior(before, after, new Change(prefix, oldEnd, prefix, newEnd));
            }

            changes.Add(new Change(oldStart, i, newStart, j));
        }

        return changes;
    }

    // A draft can contain edits on both sides of styled text. Align its changed middle
    // by whole graphemes, bounding the LCS table so a large paste stays a single edit.
    private static List<Change> MatchInterior(string before, string after, Change middle)
    {
        int oldLength = middle.End - middle.Start;
        int newLength = middle.NewEnd - middle.NewStart;
        if (oldLength == 0 || newLength == 0 || (oldLength + 1L) * (newLength + 1L) > 65536)
        {
            return [middle];
        }

        int[] old = [.. StringInfo.ParseCombiningCharacters(before.Substring(middle.Start, oldLength)), oldLength];
        int[] next = [.. StringInfo.ParseCombiningCharacters(after.Substring(middle.NewStart, newLength)), newLength];
        bool Equal(int i, int j) => before.AsSpan(middle.Start + old[i], old[i + 1] - old[i])
            .SequenceEqual(after.AsSpan(middle.NewStart + next[j], next[j + 1] - next[j]));

        var matches = new int[old.Length, next.Length];
        for (int i = old.Length - 2; i >= 0; i--)
        {
            for (int j = next.Length - 2; j >= 0; j--)
            {
                matches[i, j] = Equal(i, j)
                    ? 1 + matches[i + 1, j + 1]
                    : Math.Max(matches[i + 1, j], matches[i, j + 1]);
            }
        }

        var changes = new List<Change>();
        int x = 0;
        int y = 0;
        while (x < old.Length - 1 || y < next.Length - 1)
        {
            int from = x;
            int to = y;
            while (x < old.Length - 1 && y < next.Length - 1 && !Equal(x, y))
            {
                if (matches[x + 1, y] >= matches[x, y + 1]) { x++; }
                else { y++; }
            }

            if (x == old.Length - 1 || y == next.Length - 1)
            {
                x = old.Length - 1;
                y = next.Length - 1;
            }

            if (from != x || to != y)
            {
                changes.Add(new Change(middle.Start + old[from], middle.Start + old[x],
                    middle.NewStart + next[to], middle.NewStart + next[y]));
            }

            x++;
            y++;
        }

        return changes;
    }

    // Insertions at an edge stay outside the run; insertions in its interior inherit it.
    private static int Map(int offset, List<Change> changes, bool isStart)
    {
        int low = 0;
        int high = changes.Count;
        while (low < high)
        {
            int mid = low + (high - low) / 2;
            if (changes[mid].Start < offset || (isStart && changes[mid].Start == offset))
            {
                low = mid + 1;
            }
            else
            {
                high = mid;
            }
        }

        if (low == 0)
        {
            return offset;
        }

        var change = changes[low - 1];
        if (offset >= change.End)
        {
            return change.NewEnd + (offset - change.End);
        }

        return offset == change.Start || !isStart ? change.NewStart : change.NewEnd;
    }
}
