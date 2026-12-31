using Clipper2Lib;
using SkiaSharp;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Domain.Stickers;
using Ziwa.Rendering.Assets;

namespace Ziwa.Rendering.Geometry;

public sealed class ClipperVectorPathEngine
{
    private readonly IRenderAssetProvider _assetProvider;

    public ClipperVectorPathEngine(IRenderAssetProvider assetProvider)
    {
        ArgumentNullException.ThrowIfNull(assetProvider);
        _assetProvider = assetProvider;
    }

    public (RectMm BoundsMm, string NormalizedSvgPathData)? ComputeBooleanOperation(
        IReadOnlyList<ShapeNode> shapes,
        VectorBooleanOpKind operation)
    {
        if (shapes is null || shapes.Count < 2)
        {
            return null;
        }

        var shapePathList = new List<Paths64>(shapes.Count);
        foreach (ShapeNode shape in shapes)
        {
            if (shape.Kind is ShapeKind.Line or ShapeKind.Arc)
            {
                continue;
            }

            using SKPath skPath = BuildRotatedShapePath(shape);
            Paths64 paths = ClipperPathBridge.SkPathToPaths64(skPath);
            if (paths.Count > 0)
            {
                shapePathList.Add(Clipper.Union(paths, FillRule.NonZero));
            }
        }

        if (shapePathList.Count < 2)
        {
            return null;
        }

        Paths64 result;
        switch (operation)
        {
            case VectorBooleanOpKind.Union:
                {
                    var all = new Paths64();
                    foreach (Paths64 sp in shapePathList)
                    {
                        all.AddRange(sp);
                    }

                    result = Clipper.Union(all, FillRule.NonZero);
                    break;
                }

            case VectorBooleanOpKind.Difference:
                result = shapePathList[0];
                for (int i = 1; i < shapePathList.Count; i++)
                {
                    result = Clipper.Difference(result, shapePathList[i], FillRule.NonZero);
                }

                break;

            case VectorBooleanOpKind.Intersection:
                result = shapePathList[0];
                for (int i = 1; i < shapePathList.Count; i++)
                {
                    result = Clipper.Intersect(result, shapePathList[i], FillRule.NonZero);
                }

                break;

            case VectorBooleanOpKind.Xor:
                result = shapePathList[0];
                for (int i = 1; i < shapePathList.Count; i++)
                {
                    result = Clipper.Xor(result, shapePathList[i], FillRule.NonZero);
                }

                break;

            default:
                return null;
        }

        return ClipperPathBridge.Paths64ToNormalizedSvg(result);
    }

    public (RectMm BoundsMm, string NormalizedSvgPathData)? ComputeDieCutContour(
        SceneNode node,
        double offsetMm)
    {
        ArgumentNullException.ThrowIfNull(node);

        double safeOffset = double.IsFinite(offsetMm) ? Math.Clamp(offsetMm, 0.0, 15.0) : 0.0;
        Paths64? basePaths = null;

        switch (node)
        {
            case ImageNode image:
                using (AssetImageLease lease = _assetProvider.AcquireImage(image.CurrentAssetId, RenderQualityMode.InteractivePreview))
                {
                    if (lease.Image is not null)
                    {
                        basePaths = AlphaContourTracer.TryTraceVisibleAlphaContourMm(lease.Image, image);
                    }
                }

                if (basePaths is null || basePaths.Count == 0)
                {
                    using SKPath fallback = MaskPathBuilder.BuildMaskPath(image.Mask, ToSkRect(image.BoundsMm), image.CornerRadiusMm);
                    basePaths = ClipperPathBridge.SkPathToPaths64(fallback);
                }

                break;

            case ShapeNode shape when shape.Kind is not (ShapeKind.Line or ShapeKind.Arc):
                using (SKPath shapePath = MaskPathBuilder.BuildShapePath(shape))
                {
                    basePaths = ClipperPathBridge.SkPathToPaths64(shapePath);
                }

                break;

            case StickerNode sticker:
                using (SKPath stickerPath = BuildStickerContourPath(sticker))
                {
                    basePaths = ClipperPathBridge.SkPathToPaths64(stickerPath);
                }

                break;

            default:
                return null;
        }

        if (basePaths is null || basePaths.Count == 0)
        {
            return null;
        }

        if (Math.Abs(node.RotationDeg) > 0.0001)
        {
            using SKPath raw = ClipperPathBridge.Paths64ToSkPath(basePaths);
            raw.Transform(SKMatrix.CreateRotationDegrees(
                (float)node.RotationDeg,
                (float)node.BoundsMm.CenterX,
                (float)node.BoundsMm.CenterY));
            basePaths = ClipperPathBridge.SkPathToPaths64(raw);
        }

        Paths64 inflated = ClipperPathBridge.InflatePathsMm(basePaths, safeOffset);
        return ClipperPathBridge.Paths64ToNormalizedSvg(inflated);
    }

    public static SKPath BuildStickerContourPath(StickerNode sticker)
    {
        SKRect rect = ToSkRect(sticker.BoundsMm);
        StickerTemplateDefinition def = ParametricStickerCatalog.ResolveTemplate(sticker.TemplateId);
        switch (def.ContourKind)
        {
            case StickerContourKind.Circle:
            case StickerContourKind.Ellipse:
                {
                    var path = new SKPath();
                    path.AddOval(rect);
                    return path;
                }

            case StickerContourKind.ScallopedSeal:
                return MaskPathBuilder.BuildMaskPath(MaskShapeKind.Seal, rect);

            case StickerContourKind.Hexagon:
                return MaskPathBuilder.BuildMaskPath(MaskShapeKind.Hexagon, rect);

            case StickerContourKind.Shield:
                return MaskPathBuilder.BuildShieldPath(rect);

            default:
                {
                    var path = new SKPath();
                    float radius = Math.Min(rect.Width, rect.Height) * 0.08f;
                    using var rr = new SKRoundRect(rect, radius, radius);
                    path.AddRoundRect(rr);
                    return path;
                }
        }
    }

    private static SKPath BuildRotatedShapePath(ShapeNode shape)
    {
        SKPath path = MaskPathBuilder.BuildShapePath(shape);
        if (Math.Abs(shape.RotationDeg) > 0.0001)
        {
            path.Transform(SKMatrix.CreateRotationDegrees(
                (float)shape.RotationDeg,
                (float)shape.BoundsMm.CenterX,
                (float)shape.BoundsMm.CenterY));
        }

        return path;
    }

    private static SKRect ToSkRect(RectMm rect) =>
        SKRect.Create((float)rect.X, (float)rect.Y, (float)rect.Width, (float)rect.Height);
}
