using Ziwa.Application.Interaction;
using Ziwa.Domain.Collage;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    private string FormatCropHudText(string prefix, CropSpec cropSpec, AssetId assetId, double logicalW, double logicalH)
    {
        if (AssetRegistrar?.TryGetAssetDimensions(assetId) is { WidthPx: > 0, HeightPx: > 0 } dims &&
            logicalW > 0.0 && logicalH > 0.0)
        {
            double effZoom = Math.Max(1.0, cropSpec.Zoom);
            double dpiX = (dims.WidthPx / effZoom) / (logicalW / DomainMath.MmPerInch);
            double dpiY = (dims.HeightPx / effZoom) / (logicalH / DomainMath.MmPerInch);
            double effDpi = Math.Min(dpiX, dpiY);
            return $"{prefix} {cropSpec.Zoom:0.00}× · {effDpi:0} DPI";
        }

        return $"{prefix} {cropSpec.Zoom:0.00}×";
    }

    private static bool TryGetCropTarget(
        PageModel page,
        NodeId nodeId,
        out SceneNode? node,
        out CropSpec crop,
        out AssetId assetId,
        out bool flipHorizontal,
        out bool flipVertical)
    {
        node = page.Nodes.FirstOrDefault(n => n.Id == nodeId);
        if (node is ImageNode img)
        {
            crop = img.Crop;
            assetId = img.CurrentAssetId;
            flipHorizontal = img.FlipHorizontal;
            flipVertical = img.FlipVertical;
            return true;
        }

        if (node is ShapeNode { Fill: ImageShapeFill fill } shape)
        {
            crop = fill.Crop;
            assetId = fill.CurrentAssetId;
            flipHorizontal = fill.FlipHorizontal;
            flipVertical = fill.FlipVertical;
            return true;
        }

        crop = CropSpec.Identity;
        assetId = AssetId.Empty;
        flipHorizontal = false;
        flipVertical = false;
        return false;
    }

    private (int WidthPx, int HeightPx) ResolveAssetDimensionsForCrop(AssetId assetId)
    {
        if (AssetRegistrar?.TryGetAssetDimensions(assetId) is { WidthPx: > 0, HeightPx: > 0 } dims)
        {
            return (dims.WidthPx, dims.HeightPx);
        }

        if (SceneRenderer is not null)
        {
            using AssetImageLease lease = SceneRenderer.AcquirePreviewImage(assetId);
            if (lease.Image is not null)
            {
                return (lease.Image.Width, lease.Image.Height);
            }
        }

        return (0, 0);
    }

    private static (double DeltaPanX, double DeltaPanY) ComputeSlotCropPanDelta(double pageDxMm, double pageDyMm, CollageSlot slot)
    {
        double fx = slot.FlipHorizontal ? -pageDxMm : pageDxMm;
        double fy = slot.FlipVertical ? -pageDyMm : pageDyMm;
        int turns = ((slot.QuarterTurns % 4) + 4) % 4;
        (double imgDx, double imgDy) = turns switch
        {
            1 => (fy, -fx),
            2 => (-fx, -fy),
            3 => (-fy, fx),
            _ => (fx, fy),
        };

        double fineRot = double.IsFinite(slot.RotationDeg) ? slot.RotationDeg : 0.0;
        if (Math.Abs(fineRot) > 0.0001)
        {
            double rad = -fineRot * Math.PI / 180.0;
            double cos = Math.Cos(rad);
            double sin = Math.Sin(rad);
            double rx = (imgDx * cos) - (imgDy * sin);
            double ry = (imgDx * sin) + (imgDy * cos);
            imgDx = rx;
            imgDy = ry;
        }

        bool swapsAxes = turns is 1 or 3;
        double logicalW = swapsAxes ? slot.BoundsMm.Height : slot.BoundsMm.Width;
        double logicalH = swapsAxes ? slot.BoundsMm.Width : slot.BoundsMm.Height;
        return (-imgDx / Math.Max(1.0, logicalW), -imgDy / Math.Max(1.0, logicalH));
    }

    private CropSpec ComputeCursorLockedSlotPan(CollageSlot slot, double pageDxMm, double pageDyMm)
    {
        if (slot.AssignedAssetId is { IsEmpty: false } assetId)
        {
            (int imgW, int imgH) = ResolveAssetDimensionsForCrop(assetId);
            if (imgW > 0 && imgH > 0)
            {
                int turns = ((slot.QuarterTurns % 4) + 4) % 4;
                bool swaps = turns is 1 or 3;
                double logicalW = swaps ? slot.BoundsMm.Height : slot.BoundsMm.Width;
                double logicalH = swaps ? slot.BoundsMm.Width : slot.BoundsMm.Height;
                double totalRot = (turns * 90.0) + (double.IsFinite(slot.RotationDeg) ? slot.RotationDeg : 0.0);
                var logicalFrame = new RectMm(0.0, 0.0, logicalW, logicalH);
                return CropGeometryMath.ComputeCursorLockedPan(
                    logicalFrame,
                    slot.EffectiveCrop,
                    imgW,
                    imgH,
                    totalRot,
                    slot.FlipHorizontal,
                    slot.FlipVertical,
                    pageDxMm,
                    pageDyMm);
            }
        }

        (double dPanX, double dPanY) = ComputeSlotCropPanDelta(pageDxMm, pageDyMm, slot);
        return slot.EffectiveCrop with
        {
            PanX = Math.Clamp(slot.EffectiveCrop.PanX + dPanX, -1.0, 1.0),
            PanY = Math.Clamp(slot.EffectiveCrop.PanY + dPanY, -1.0, 1.0),
        };
    }

    private static RectMm ComputeProposedCropLocalFrame(
        RectMm orig,
        TransformHandleKind handle,
        double localX,
        double localY,
        double? lockedAspectRatio)
    {
        double left = orig.X;
        double top = orig.Y;
        double right = orig.Right;
        double bottom = orig.Bottom;

        switch (handle)
        {
            case TransformHandleKind.Left:
                left = localX;
                break;
            case TransformHandleKind.Right:
                right = localX;
                break;
            case TransformHandleKind.Top:
                top = localY;
                break;
            case TransformHandleKind.Bottom:
                bottom = localY;
                break;
            case TransformHandleKind.TopLeft:
                left = localX;
                top = localY;
                break;
            case TransformHandleKind.TopRight:
                right = localX;
                top = localY;
                break;
            case TransformHandleKind.BottomRight:
                right = localX;
                bottom = localY;
                break;
            case TransformHandleKind.BottomLeft:
                left = localX;
                bottom = localY;
                break;
        }

        if (right < left + 2.0)
        {
            if (handle is TransformHandleKind.Left or TransformHandleKind.TopLeft or TransformHandleKind.BottomLeft)
            {
                left = right - 2.0;
            }
            else
            {
                right = left + 2.0;
            }
        }

        if (bottom < top + 2.0)
        {
            if (handle is TransformHandleKind.Top or TransformHandleKind.TopLeft or TransformHandleKind.TopRight)
            {
                top = bottom - 2.0;
            }
            else
            {
                bottom = top + 2.0;
            }
        }

        if (lockedAspectRatio is { } ar && double.IsFinite(ar) && ar > 0.05)
        {
            double w = right - left;
            double h = bottom - top;
            bool isHorizEdge = handle is TransformHandleKind.Left or TransformHandleKind.Right;
            bool isVertEdge = handle is TransformHandleKind.Top or TransformHandleKind.Bottom;

            if (isHorizEdge || (!isVertEdge && (w / Math.Max(0.001, h)) >= ar))
            {
                double newH = Math.Max(2.0, w / ar);
                if (handle is TransformHandleKind.TopLeft or TransformHandleKind.TopRight)
                {
                    top = bottom - newH;
                }
                else if (handle is TransformHandleKind.BottomLeft or TransformHandleKind.BottomRight)
                {
                    bottom = top + newH;
                }
                else
                {
                    double cy = orig.CenterY;
                    top = cy - (newH * 0.5);
                    bottom = cy + (newH * 0.5);
                }
            }
            else
            {
                double newW = Math.Max(2.0, h * ar);
                if (handle is TransformHandleKind.TopLeft or TransformHandleKind.BottomLeft)
                {
                    left = right - newW;
                }
                else if (handle is TransformHandleKind.TopRight or TransformHandleKind.BottomRight)
                {
                    right = left + newW;
                }
                else
                {
                    double cx = orig.CenterX;
                    left = cx - (newW * 0.5);
                    right = cx + (newW * 0.5);
                }
            }
        }

        return new RectMm(left, top, right - left, bottom - top);
    }
}
