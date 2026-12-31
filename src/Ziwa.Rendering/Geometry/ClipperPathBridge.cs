using System.Globalization;
using System.Text;
using Clipper2Lib;
using SkiaSharp;
using Ziwa.Domain.Primitives;

namespace Ziwa.Rendering.Geometry;

public static class ClipperPathBridge
{
    public const double FixedScale = 1000.0; // 1 micron precision in mm space

    public static Paths64 SkPathToPaths64(SKPath path, double flattenStepMm = 0.25)
    {
        ArgumentNullException.ThrowIfNull(path);

        double step = Math.Clamp(flattenStepMm, 0.05, 5.0);
        var result = new Paths64();
        using var measure = new SKPathMeasure(path, forceClosed: false);

        do
        {
            float length = measure.Length;
            if (length <= 0.001f || !float.IsFinite(length))
            {
                continue;
            }

            int segments = Math.Clamp((int)Math.Ceiling(length / step), 4, 2048);
            var contour = new Path64(segments);
            float actualStep = length / segments;

            for (int i = 0; i < segments; i++)
            {
                if (measure.GetPosition(i * actualStep, out SKPoint pt) &&
                    float.IsFinite(pt.X) && float.IsFinite(pt.Y))
                {
                    var next = new Point64(
                        (long)Math.Round(pt.X * FixedScale),
                        (long)Math.Round(pt.Y * FixedScale));
                    if (contour.Count == 0 || contour[^1] != next)
                    {
                        contour.Add(next);
                    }
                }
            }

            if (contour.Count >= 3)
            {
                result.Add(contour);
            }
        }
        while (measure.NextContour());

        return result;
    }

    public static SKPath Paths64ToSkPath(Paths64 paths)
    {
        var skPath = new SKPath { FillType = SKPathFillType.EvenOdd };
        if (paths is null || paths.Count == 0)
        {
            return skPath;
        }

        foreach (Path64 contour in paths)
        {
            if (contour.Count < 3)
            {
                continue;
            }

            skPath.MoveTo((float)(contour[0].X / FixedScale), (float)(contour[0].Y / FixedScale));
            for (int i = 1; i < contour.Count; i++)
            {
                skPath.LineTo((float)(contour[i].X / FixedScale), (float)(contour[i].Y / FixedScale));
            }

            skPath.Close();
        }

        return skPath;
    }

    public static Paths64 InflatePathsMm(Paths64 paths, double offsetMm)
    {
        if (paths is null || paths.Count == 0)
        {
            return [];
        }

        double clampedOffset = Math.Clamp(offsetMm, -15.0, 15.0);
        if (Math.Abs(clampedOffset) < 0.001)
        {
            return Clipper.Union(paths, FillRule.NonZero);
        }

        Paths64 unioned = Clipper.Union(paths, FillRule.NonZero);
        Paths64 inflated = Clipper.InflatePaths(
            unioned,
            clampedOffset * FixedScale,
            JoinType.Round,
            EndType.Polygon,
            miterLimit: 2.0,
            arcTolerance: 25.0);
        return Clipper.SimplifyPaths(inflated, epsilon: 15.0);
    }

    public static (RectMm BoundsMm, string NormalizedSvgPathData)? Paths64ToNormalizedSvg(Paths64 paths)
    {
        if (paths is null || paths.Count == 0)
        {
            return null;
        }

        Paths64 cleaned = Clipper.SimplifyPaths(paths, epsilon: 10.0);
        if (cleaned.Count == 0)
        {
            return null;
        }

        Rect64 rect64 = Clipper.GetBounds(cleaned);
        if (rect64.Width <= 0 || rect64.Height <= 0)
        {
            return null;
        }

        double minX = rect64.left / FixedScale;
        double minY = rect64.top / FixedScale;
        double widthMm = Math.Max(0.1, rect64.Width / FixedScale);
        double heightMm = Math.Max(0.1, rect64.Height / FixedScale);
        var bounds = new RectMm(minX, minY, widthMm, heightMm);

        var sb = new StringBuilder(cleaned.Count * 64);
        foreach (Path64 contour in cleaned)
        {
            if (contour.Count < 3)
            {
                continue;
            }

            for (int i = 0; i < contour.Count; i++)
            {
                double nx = Math.Clamp(((contour[i].X / FixedScale) - minX) / widthMm, 0.0, 1.0);
                double ny = Math.Clamp(((contour[i].Y / FixedScale) - minY) / heightMm, 0.0, 1.0);
                sb.Append(i == 0 ? 'M' : 'L');
                sb.Append(nx.ToString("0.#####", CultureInfo.InvariantCulture));
                sb.Append(' ');
                sb.Append(ny.ToString("0.#####", CultureInfo.InvariantCulture));
                sb.Append(' ');
            }

            sb.Append("Z ");
        }

        string svg = sb.ToString().TrimEnd();
        return svg.Length == 0 ? null : (bounds, svg);
    }
}
