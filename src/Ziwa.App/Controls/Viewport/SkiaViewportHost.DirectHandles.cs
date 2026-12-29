using System.Collections.Immutable;
using Avalonia;
using SkiaSharp;
using Ziwa.Application.Interaction;
using Ziwa.Domain.Models;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering;
using Ziwa.Rendering.Viewport;

namespace Ziwa.App.Controls;

public sealed partial class SkiaViewportHost
{
    private const double DirectHandleHitRadiusDip = 9.0;
    private const double LiveCornerMinInsetDip = 10.0;

    private DirectNodeHandleKind _hoveredDirectHandle;
    private DirectNodeHandleKind _activeDirectHandle;
    private NodeId _directHandleNodeId;
    private double _directHandleLiveCornerMm;
    private double _directHandleLiveCurveBend;

    private ZiwaDocument? _ctrlDupBaseDoc;
    private ImmutableArray<NodeId> _ctrlDupCreatedIds = [];
    private HashSet<NodeId>? _ctrlDupCreatedSet;
    private bool _ctrlDupMoved;

    public bool TryGetDirectNodeHandlePointsDip(out Point cornerDip, out Point curveBendDip, out Point oversetDip)
    {
        cornerDip = default;
        curveBendDip = default;
        oversetDip = default;
        if (Session is null)
        {
            return false;
        }

        PageModel page = Session.EffectiveDocument.ActivePage;
        bool any = false;
        if (TryGetCornerHandleDip(page, Viewport, Session.SelectedNodeIds, Session.ActiveCropNodeId, out _, out SKPoint cDip, out _))
        {
            cornerDip = new Point(cDip.X, cDip.Y);
            any = true;
        }

        if (TryGetCurveBendHandleDip(page, Viewport, Session.SelectedNodeIds, Session.ActiveCropNodeId, out _, out SKPoint bDip))
        {
            curveBendDip = new Point(bDip.X, bDip.Y);
            any = true;
        }

        if (TryHitTextOversetBadgeDip(page, Viewport, null, out _, out SKPoint oDip))
        {
            oversetDip = new Point(oDip.X, oDip.Y);
            any = true;
        }

        return any;
    }

    private static bool TryGetCornerHandleDip(
        PageModel page,
        ViewportTransform viewport,
        ImmutableArray<NodeId> selectedIds,
        NodeId? activeCropId,
        out SceneNode? targetNode,
        out SKPoint handleDip,
        out double cornerMm)
    {
        targetNode = null;
        handleDip = default;
        cornerMm = 0.0;
        if (activeCropId is not null || selectedIds.Length != 1)
        {
            return false;
        }

        SceneNode? node = page.Nodes.FirstOrDefault(n => n.Id == selectedIds[0]);
        if (node is null || node.IsLocked || !node.IsVisible)
        {
            return false;
        }

        if (node is ImageNode { Mask: MaskShapeKind.None } img)
        {
            cornerMm = img.CornerRadiusMm;
        }
        else if (node is ShapeNode { Kind: ShapeKind.Rectangle } rectShape)
        {
            cornerMm = rectShape.Radii.TopLeft;
        }
        else
        {
            return false;
        }

        float scale = (float)Math.Max(0.1, viewport.DipPerMm);
        float wDip = (float)(node.BoundsMm.Width * scale);
        float hDip = (float)(node.BoundsMm.Height * scale);
        if (wDip < 28f || hDip < 28f)
        {
            return false;
        }

        (double tlx, double tly) = viewport.PageMmToDip(node.BoundsMm.X, node.BoundsMm.Y);
        (double cx, double cy) = viewport.PageMmToDip(node.BoundsMm.CenterX, node.BoundsMm.CenterY);
        float maxInset = Math.Min(wDip, hDip) * 0.45f;
        float insetDip = (float)Math.Clamp(cornerMm * scale, LiveCornerMinInsetDip, maxInset);
        handleDip = RotateDip(new SKPoint((float)tlx + insetDip, (float)tly + insetDip), new SKPoint((float)cx, (float)cy), (float)node.RotationDeg);
        targetNode = node;
        return true;
    }

    private static bool TryGetCurveBendHandleDip(
        PageModel page,
        ViewportTransform viewport,
        ImmutableArray<NodeId> selectedIds,
        NodeId? activeCropId,
        out TextNode? textNode,
        out SKPoint handleDip)
    {
        textNode = null;
        handleDip = default;
        if (activeCropId is not null || selectedIds.Length != 1)
        {
            return false;
        }

        if (page.Nodes.FirstOrDefault(n => n.Id == selectedIds[0]) is not TextNode { IsLocked: false, IsVisible: true, Curve: { Kind: TextCurveKind.ArcUp or TextCurveKind.ArcDown } curve } txt)
        {
            return false;
        }

        double bend = Math.Clamp(curve.BendFactor, 0.2, 1.0);
        double offsetFromEdgeMm = Math.Clamp((1.0 - bend) * txt.BoundsMm.Height * 0.35, 3.0, txt.BoundsMm.Height * 0.42);
        double localY = curve.Kind == TextCurveKind.ArcUp
            ? txt.BoundsMm.Y + offsetFromEdgeMm
            : txt.BoundsMm.Bottom - offsetFromEdgeMm;
        (double hx, double hy) = viewport.PageMmToDip(txt.BoundsMm.CenterX, localY);
        (double cx, double cy) = viewport.PageMmToDip(txt.BoundsMm.CenterX, txt.BoundsMm.CenterY);
        handleDip = RotateDip(new SKPoint((float)hx, (float)hy), new SKPoint((float)cx, (float)cy), (float)txt.RotationDeg);
        textNode = txt;
        return true;
    }

    private bool TryHitTextOversetBadgeDip(
        PageModel page,
        ViewportTransform viewport,
        Point? hitDip,
        out TextNode? oversetNode,
        out SKPoint badgeCenterDip)
    {
        oversetNode = null;
        badgeCenterDip = default;
        if (SceneRenderer is null)
        {
            return false;
        }

        float scale = (float)Math.Max(0.1, viewport.DipPerMm);
        double hitRadSq = 10.0 * 10.0;
        for (int i = page.Nodes.Length - 1; i >= 0; i--)
        {
            if (page.Nodes[i] is not TextNode { IsVisible: true, IsLocked: false, WrapToFrame: true } textNode ||
                textNode.Curve is { Kind: not TextCurveKind.None } ||
                !SceneRenderer.HasTextOverflow(textNode))
            {
                continue;
            }

            (double nx, double ny) = viewport.PageMmToDip(textNode.BoundsMm.X, textNode.BoundsMm.Y);
            (double ncx, double ncy) = viewport.PageMmToDip(textNode.BoundsMm.CenterX, textNode.BoundsMm.CenterY);
            var nRect = SKRect.Create((float)nx, (float)ny, (float)(textNode.BoundsMm.Width * scale), (float)(textNode.BoundsMm.Height * scale));
            if (nRect.Width < 12f || nRect.Height < 12f)
            {
                continue;
            }

            const float boxSize = 10f;
            float bx = nRect.Width > 22f ? nRect.Right - boxSize - 3f : nRect.Right - (boxSize * 0.5f);
            float by = nRect.Height > 22f ? nRect.Bottom - boxSize - 3f : nRect.Bottom - (boxSize * 0.5f);
            SKPoint center = RotateDip(new SKPoint(bx + (boxSize * 0.5f), by + (boxSize * 0.5f)), new SKPoint((float)ncx, (float)ncy), (float)textNode.RotationDeg);
            if (hitDip is null || DistSq(hitDip.Value, center) <= hitRadSq)
            {
                oversetNode = textNode;
                badgeCenterDip = center;
                return true;
            }
        }

        return false;
    }

    private DirectNodeHandleKind HitTestDirectNodeHandle(PageModel page, Point viewportDip, out SceneNode? targetNode)
    {
        targetNode = null;
        if (Session is null)
        {
            return DirectNodeHandleKind.None;
        }

        double radSq = DirectHandleHitRadiusDip * DirectHandleHitRadiusDip;
        if (TryHitTextOversetBadgeDip(page, Viewport, viewportDip, out TextNode? oversetTxt, out _) && oversetTxt is not null)
        {
            targetNode = oversetTxt;
            return DirectNodeHandleKind.TextOversetBadge;
        }

        if (TryGetCurveBendHandleDip(page, Viewport, Session.SelectedNodeIds, Session.ActiveCropNodeId, out TextNode? curveTxt, out SKPoint bDip) &&
            curveTxt is not null &&
            DistSq(viewportDip, bDip) <= radSq)
        {
            targetNode = curveTxt;
            return DirectNodeHandleKind.TextCurveBend;
        }

        if (TryGetCornerHandleDip(page, Viewport, Session.SelectedNodeIds, Session.ActiveCropNodeId, out SceneNode? cornerNode, out SKPoint cDip, out _) &&
            cornerNode is not null &&
            DistSq(viewportDip, cDip) <= radSq)
        {
            targetNode = cornerNode;
            return DirectNodeHandleKind.CornerRadius;
        }

        return DirectNodeHandleKind.None;
    }

    private bool TryBeginDirectNodeHandleDrag(PageModel page, Point viewportDip)
    {
        if (Session is null || SceneRenderer is null)
        {
            return false;
        }

        DirectNodeHandleKind kind = HitTestDirectNodeHandle(page, viewportDip, out SceneNode? target);
        if (kind == DirectNodeHandleKind.None || target is null)
        {
            return false;
        }

        if (kind == DirectNodeHandleKind.TextOversetBadge && target is TextNode oversetText)
        {
            MeasuredTextMetrics metrics = SceneRenderer.MeasureTextMetrics(oversetText);
            Session.ApplyCommand(
                "ملاءمة إطار النص",
                doc => FreeformSceneOperations.FitTextFrameToContent(doc, oversetText.Id, metrics.TightWidthMm, metrics.TightHeightMm));
            return true;
        }

        _activeDirectHandle = kind;
        _directHandleNodeId = target.Id;

        if (kind == DirectNodeHandleKind.CornerRadius)
        {
            _directHandleLiveCornerMm = target switch
            {
                ImageNode img => img.CornerRadiusMm,
                ShapeNode sh => sh.Radii.TopLeft,
                _ => 0.0,
            };
            Session.BeginInteraction("تعديل استدارة الزوايا");
            _dragMode = DragMode.NodeCornerRadius;
            SetCursorIfChanged(TopLeftCornerCursor);
            return true;
        }

        if (kind == DirectNodeHandleKind.TextCurveBend && target is TextNode { Curve: { } curve })
        {
            _directHandleLiveCurveBend = curve.BendFactor;
            Session.BeginInteraction("تعديل انحناء النص");
            _dragMode = DragMode.TextCurveBend;
            SetCursorIfChanged(SizeNorthSouthCursor);
            return true;
        }

        return false;
    }

    private bool TryResetDirectNodeHandleOnDoubleClick(PageModel page, Point viewportDip)
    {
        if (Session is null)
        {
            return false;
        }

        DirectNodeHandleKind kind = HitTestDirectNodeHandle(page, viewportDip, out SceneNode? target);
        if (target is null)
        {
            return false;
        }

        if (kind == DirectNodeHandleKind.CornerRadius)
        {
            if (target is ImageNode img)
            {
                Session.ApplyCommand("تصفير استدارة الزوايا", doc => FreeformSceneOperations.UpdateImageFrameStyle(doc, img.Id, cornerRadiusMm: 0.0));
                return true;
            }

            if (target is ShapeNode sh)
            {
                Session.ApplyCommand("تصفير استدارة الزوايا", doc => FreeformSceneOperations.UpdateShapeNodeStyle(doc, sh.Id, radii: CornerRadiiMm.None));
                return true;
            }
        }
        else if (kind == DirectNodeHandleKind.TextCurveBend && target is TextNode { Curve: not null } txt)
        {
            Session.ApplyCommand("إعادة انحناء النص", doc => FreeformSceneOperations.UpdateTextNodeStyle(doc, txt.Id, curveBendFactor: 0.65));
            return true;
        }

        return false;
    }

    private void ApplyNodeCornerRadiusDrag(double curXMm, double curYMm, bool altHeld)
    {
        if (Session is null ||
            Session.CommittedDocument.ActivePage.Nodes.FirstOrDefault(n => n.Id == _directHandleNodeId) is not { IsLocked: false } node)
        {
            return;
        }

        (double lx, double ly) = RotatePointAround(curXMm, curYMm, node.BoundsMm.CenterX, node.BoundsMm.CenterY, -node.RotationDeg);
        double maxRadius = Math.Min(node.BoundsMm.Width, node.BoundsMm.Height) * 0.5;
        double raw = ((lx - node.BoundsMm.X) + (ly - node.BoundsMm.Y)) * 0.5;
        double nextCorner = Math.Clamp(raw, 0.0, maxRadius);
        if (!altHeld && nextCorner < 0.5)
        {
            nextCorner = 0.0;
        }

        _directHandleLiveCornerMm = nextCorner;
        if (node is ImageNode img)
        {
            Session.UpdateTransientPreview(_ => FreeformSceneOperations.UpdateImageFrameStyle(Session.CommittedDocument, img.Id, cornerRadiusMm: nextCorner));
        }
        else if (node is ShapeNode sh)
        {
            Session.UpdateTransientPreview(_ => FreeformSceneOperations.UpdateShapeNodeStyle(Session.CommittedDocument, sh.Id, radii: CornerRadiiMm.Uniform(nextCorner)));
        }
    }

    private void ApplyTextCurveBendDrag(double curXMm, double curYMm, bool altHeld)
    {
        if (Session is null ||
            Session.CommittedDocument.ActivePage.Nodes.FirstOrDefault(n => n.Id == _directHandleNodeId) is not TextNode { IsLocked: false, Curve: { } curve } txt)
        {
            return;
        }

        (_, double ly) = RotatePointAround(curXMm, curYMm, txt.BoundsMm.CenterX, txt.BoundsMm.CenterY, -txt.RotationDeg);
        double span = Math.Max(4.0, txt.BoundsMm.Height * 0.45);
        double t = curve.Kind == TextCurveKind.ArcUp
            ? 1.0 - ((ly - txt.BoundsMm.Y) / span)
            : 1.0 - ((txt.BoundsMm.Bottom - ly) / span);
        double nextBend = Math.Clamp(t, 0.2, 1.0);
        if (!altHeld && Math.Abs(nextBend - 0.65) < 0.03)
        {
            nextBend = 0.65;
        }

        _directHandleLiveCurveBend = nextBend;
        Session.UpdateTransientPreview(_ => FreeformSceneOperations.UpdateTextNodeStyle(Session.CommittedDocument, txt.Id, curveBendFactor: nextBend));
    }

    private void TryPrepareCtrlDuplicateDrag()
    {
        if (Session is null || Session.SelectedNodeIds.IsDefaultOrEmpty)
        {
            return;
        }

        ZiwaDocument dupDoc = FreeformSceneOperations.DuplicateSelection(
            Session.CommittedDocument,
            Session.SelectedNodeIds,
            out ImmutableArray<NodeId> createdIds,
            offsetMm: 0.0);
        if (!createdIds.IsDefaultOrEmpty)
        {
            _ctrlDupBaseDoc = dupDoc;
            _ctrlDupCreatedIds = createdIds;
            _ctrlDupCreatedSet = createdIds.ToHashSet();
            _ctrlDupMoved = false;
        }
    }

    private void ClearDirectHandleAndDupState()
    {
        _activeDirectHandle = DirectNodeHandleKind.None;
        _directHandleNodeId = default;
        _ctrlDupBaseDoc = null;
        _ctrlDupCreatedIds = [];
        _ctrlDupCreatedSet = null;
        _ctrlDupMoved = false;
    }

    private sealed partial class ViewportDrawOperation
    {
        private void DrawDirectNodeHandles(SKCanvas canvas, float scale)
        {
            if (_page is null)
            {
                return;
            }

            using var whiteFill = new SKPaint { Style = SKPaintStyle.Fill, Color = SKColors.White, IsAntialias = true };
            using var accentFill = new SKPaint { Style = SKPaintStyle.Fill, Color = _accentColor, IsAntialias = true };
            using var accentStroke = new SKPaint { Style = SKPaintStyle.Stroke, Color = _accentColor, StrokeWidth = 1.5f, IsAntialias = true };

            if (TryGetCornerHandleDip(_page, _viewport, _selectedIds, _activeCropId, out _, out SKPoint cornerDip, out _))
            {
                bool hot = _hoveredDirectHandle == DirectNodeHandleKind.CornerRadius;
                canvas.DrawCircle(cornerDip, 5.2f, hot ? accentFill : whiteFill);
                canvas.DrawCircle(cornerDip, 5.2f, accentStroke);
                canvas.DrawCircle(cornerDip, 1.8f, hot ? whiteFill : accentFill);
            }

            if (TryGetCurveBendHandleDip(_page, _viewport, _selectedIds, _activeCropId, out _, out SKPoint bendDip))
            {
                bool hot = _hoveredDirectHandle == DirectNodeHandleKind.TextCurveBend;
                using var diamond = new SKPath();
                const float r = 5.5f;
                diamond.MoveTo(bendDip.X, bendDip.Y - r);
                diamond.LineTo(bendDip.X + r, bendDip.Y);
                diamond.LineTo(bendDip.X, bendDip.Y + r);
                diamond.LineTo(bendDip.X - r, bendDip.Y);
                diamond.Close();
                canvas.DrawPath(diamond, hot ? accentFill : whiteFill);
                canvas.DrawPath(diamond, accentStroke);
            }

            _ = scale;
        }
    }
}
