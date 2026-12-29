using Ziwa.Domain.Primitives;

namespace Ziwa.App.Controls;

public enum CanvasDropTargetKind
{
    None,
    FreeformPoint,
    CollageSlot,
    ShapeImageFill,
    ReplaceImage,
}

public readonly record struct CanvasDropTarget(
    CanvasDropTargetKind Kind,
    double PageXMm,
    double PageYMm,
    NodeId? NodeId = null,
    SlotId? SlotId = null,
    string? HintAr = null);

public sealed partial class SkiaViewportHost
{
    private enum DragMode
    {
        None,
        ViewportPan,
        MoveSelection,
        ResizeSelection,
        RotateSelection,
        CropPan,
        CropHandleResize,
        SlotCropPan,
        CollageSlotSwap,
        CollageSlotOffset,
        CollageDividerResize,
        Marquee,
    }
}
