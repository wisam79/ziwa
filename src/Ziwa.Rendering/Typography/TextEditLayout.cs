using System.Collections.Immutable;
using System.Globalization;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering;

/// <summary>
/// Immutable snapshot of straight text before rotation. Indices address the original UTF-16
/// string; all geometry is absolute page millimeters. No native layout or font is retained.
/// </summary>
public sealed class TextEditLayout
{
    private readonly record struct Cell(int Start, int End, double Leading, double Trailing)
    {
        public double Left => Math.Min(Leading, Trailing);
        public double Right => Math.Max(Leading, Trailing);
    }

    private sealed record Line(int Start, RectMm Bounds, ImmutableArray<Cell> Cells)
    {
        public double XAt(int index)
        {
            if (Cells.IsEmpty) { return Bounds.X; }
            int low = 0;
            int high = Cells.Length;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (index < Cells[mid].End) { high = mid; }
                else { low = mid + 1; }
            }
            return low < Cells.Length ? Cells[low].Leading : Cells[^1].Trailing;
        }
    }

    private readonly ImmutableArray<Line> _lines;
    private readonly string _text;
    private readonly RectMm? _clip;

    private TextEditLayout(TextNode node, ImmutableArray<Line> lines)
    {
        _text = node.Text;
        _clip = node.WrapToFrame ? node.BoundsMm : null;
        _lines = lines;
    }

    /// <summary>Tests visual line bounds, including point text outside the node but not clipped area text.</summary>
    public bool Contains(double xMm, double yMm)
    {
        if (_clip is { } clip && !Inside(clip)) { return false; }
        foreach (Line line in _lines)
        {
            if (Inside(line.Bounds)) { return true; }
        }
        return false;

        bool Inside(RectMm rect) => xMm >= rect.X && xMm <= rect.Right && yMm >= rect.Y && yMm <= rect.Bottom;
    }

    /// <summary>Returns the closest insertion point on the visual line under or nearest the pointer.</summary>
    public int HitTest(double xMm, double yMm)
    {
        int nearest = 0;
        double distance = double.PositiveInfinity;
        double centerDistance = double.PositiveInfinity;
        for (int i = 0; i < _lines.Length; i++)
        {
            RectMm bounds = _lines[i].Bounds;
            double dy = Math.Max(0, Math.Max(bounds.Y - yMm, yMm - bounds.Bottom));
            // Font ascent/descent boxes can overlap when the baseline step is tight.
            double center = Math.Abs(yMm - bounds.CenterY);
            if (dy < distance || (dy == distance && center < centerDistance))
            {
                distance = dy;
                centerDistance = center;
                nearest = i;
            }
            if (bounds.Y > yMm) { break; }
        }
        return HitLine(nearest, xMm);
    }

    /// <summary>Zero-width insertion rectangle. Interior UTF-16 positions snap to the grapheme start.</summary>
    public RectMm Caret(int utf16Index)
    {
        Line line = _lines[LineAt(utf16Index)];
        return new RectMm(line.XAt(utf16Index), line.Bounds.Y, 0, line.Bounds.Height);
    }

    /// <summary>Moves one visual line up (negative) or down (positive), preserving page X when possible.</summary>
    public int MoveVertical(int index, int direction)
    {
        int current = LineAt(index);
        int target = current + Math.Sign(direction);
        return target < 0 || target >= _lines.Length || target == current
            ? Math.Clamp(index, 0, _text.Length)
            : HitLine(target, _lines[current].XAt(index));
    }

    /// <summary>Highlights whole graphemes, keeping disjoint visual ranges separate on bidi lines.</summary>
    public IReadOnlyList<RectMm> Selection(int start, int length)
    {
        if (length <= 0 || start >= _text.Length) { return []; }
        int end = (int)Math.Min(_text.Length, (long)start + length);
        var result = ImmutableArray.CreateBuilder<RectMm>();
        var selected = new List<Cell>();
        for (int i = LineAt(start); i < _lines.Length && _lines[i].Start < end; i++)
        {
            Line line = _lines[i];
            selected.Clear();
            foreach (Cell cell in line.Cells)
            {
                if (cell.Start >= end) { break; }
                if (cell.End > start && cell.Right > cell.Left) { selected.Add(cell); }
            }

            if (selected.Count == 0 && i + 1 < _lines.Length)
            {
                // Show a selected line break even on a completely blank paragraph. Do not
                // invent advances for the whitespace discarded by soft wrapping.
                int next = _lines[i + 1].Start;
                int newline = next - 1;
                if (newline >= 0 && _text[newline] is '\n' or '\r' or '\f' or '\u0085' or '\u2028' or '\u2029')
                {
                    if (newline > 0 && _text[newline] == '\n' && _text[newline - 1] == '\r') { newline--; }
                    if (start < next && end > newline)
                    {
                        result.Add(new RectMm(line.XAt(newline), line.Bounds.Y, line.Bounds.Height * 0.1, line.Bounds.Height));
                    }
                }
            }

            selected.Sort(static (a, b) => a.Left.CompareTo(b.Left));
            int first = result.Count;
            foreach (Cell cell in selected)
            {
                if (result.Count > first && cell.Left <= result[^1].Right + 0.00001)
                {
                    RectMm previous = result[^1];
                    result[^1] = previous with { Width = Math.Max(previous.Right, cell.Right) - previous.X };
                }
                else
                {
                    result.Add(new RectMm(cell.Left, line.Bounds.Y, cell.Right - cell.Left, line.Bounds.Height));
                }
            }
        }
        return result.ToImmutable();
    }

    private int LineAt(int index)
    {
        int low = 0;
        int high = _lines.Length;
        while (low + 1 < high)
        {
            int mid = low + (high - low) / 2;
            if (_lines[mid].Start <= index) { low = mid; }
            else { high = mid; }
        }
        return low;
    }

    private int HitLine(int lineIndex, double x)
    {
        Line line = _lines[lineIndex];
        if (line.Cells.IsEmpty) { return line.Start; }
        Cell last = line.Cells[^1];
        // At a soft break the shared index belongs to the following line. Keep clicks on
        // trailing whitespace (and vertical navigation) on this line instead.
        bool softBreak = lineIndex + 1 < _lines.Length && last.End == _lines[lineIndex + 1].Start;
        int terminal = softBreak ? last.Start : last.End;
        // At a bidi transition two runs can share a trailing edge. Only the logical last
        // run uses it for its primary caret; all other carets use their leading edge.
        if (x == last.Trailing) { return terminal; }
        int best = terminal;
        double distance = Math.Abs(x - last.Trailing);
        foreach (Cell cell in line.Cells)
        {
            if (x == cell.Leading) { return cell.Start; }
            double before = Math.Abs(x - cell.Leading);
            double after = Math.Abs(x - cell.Trailing);
            if (Math.Min(before, after) < distance || (x > cell.Left && x < cell.Right))
            {
                distance = Math.Min(before, after);
                best = before <= after ? cell.Start : cell.End;
                if (x > cell.Left && x < cell.Right) { break; }
            }
        }
        return best == last.End ? terminal : best;
    }

    internal sealed class Builder(TextNode node)
    {
        private readonly record struct Cluster(int Element, double Leading, double Trailing);

        private readonly int[] _starts = [.. StringInfo.ParseCombiningCharacters(node.Text), node.Text.Length];
        private readonly List<Cluster> _clusters = [];
        private readonly ImmutableArray<Line>.Builder _lines = ImmutableArray.CreateBuilder<Line>();

        public void AddCluster(int source, double leading, double trailing) =>
            _clusters.Add(new Cluster(ElementAt(source), leading, trailing));

        public void FinishLine(int start, int end, double emptyX, double top, double height)
        {
            _clusters.Sort(static (a, b) => a.Element.CompareTo(b.Element));
            var cells = ImmutableArray.CreateBuilder<Cell>(_clusters.Count);
            double left = double.PositiveInfinity;
            double right = double.NegativeInfinity;
            int limit = ElementAt(end);
            // A rich wrap can fall inside an extended grapheme spanning fallback runs.
            // Keep the fragment's advance, but never expose an interior insertion point.
            if (_starts[limit] < end) { limit++; }
            for (int i = 0; i < _clusters.Count;)
            {
                Cluster first = _clusters[i++];
                double min = Math.Min(first.Leading, first.Trailing);
                double max = Math.Max(first.Leading, first.Trailing);
                bool rtl = first.Leading > first.Trailing;
                // Combining marks or a style/font boundary can put several glyphs or even
                // several clusters inside the same user-perceived character.
                while (i < _clusters.Count && _clusters[i].Element == first.Element)
                {
                    Cluster part = _clusters[i++];
                    if (part.Leading != part.Trailing) { rtl = part.Leading > part.Trailing; }
                    min = Math.Min(min, Math.Min(part.Leading, part.Trailing));
                    max = Math.Max(max, Math.Max(part.Leading, part.Trailing));
                }

                left = Math.Min(left, min);
                right = Math.Max(right, max);
                // A ligature has one measured advance but multiple valid grapheme stops.
                int next = i < _clusters.Count ? _clusters[i].Element : limit;
                double leading = rtl ? max : min;
                double advance = (rtl ? min - max : max - min) / (next - first.Element);
                for (int j = first.Element; j < next; j++)
                {
                    double x = leading + (j - first.Element) * advance;
                    cells.Add(new Cell(_starts[j], _starts[j + 1], x, x + advance));
                }
            }

            if (cells.Count == 0) { left = right = emptyX; }
            _lines.Add(new Line(start, new RectMm(left, top, right - left, height), cells.ToImmutable()));
            _clusters.Clear();
        }

        public TextEditLayout Build() => new(node, _lines.ToImmutable());

        private int ElementAt(int source)
        {
            int index = Array.BinarySearch(_starts, source);
            return index >= 0 ? index : ~index - 1;
        }
    }
}
