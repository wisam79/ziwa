using SkiaSharp;
using Ziwa.Domain.Ai;

namespace Ziwa.Rendering.Ai;

public sealed class EditableAlphaMask
{
    private const int MaxUndoSteps = 50;

    private readonly byte[] _alpha;
    private readonly byte[] _initialAiAlpha;
    private readonly Stack<MaskPatchDelta> _undoStack = new();
    private readonly Stack<MaskPatchDelta> _redoStack = new();
    private byte[]? _strokeBeforeSnapshot;
    private SKRectI _strokeDirtyBounds;
    private bool _hasStrokeChanges;

    public EditableAlphaMask(int width, int height, ReadOnlySpan<byte> initialAlpha, ReadOnlySpan<byte> autoAiBaselineAlpha = default)
    {
        if (width <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "Mask width must be positive.");
        }

        if (height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(height), "Mask height must be positive.");
        }

        int expectedLen = checked(width * height);
        if (initialAlpha.Length != expectedLen)
        {
            throw new ArgumentException($"Alpha length ({initialAlpha.Length}) must equal width*height ({expectedLen}).", nameof(initialAlpha));
        }

        Width = width;
        Height = height;
        _alpha = initialAlpha.ToArray();

        if (!autoAiBaselineAlpha.IsEmpty)
        {
            if (autoAiBaselineAlpha.Length != expectedLen)
            {
                throw new ArgumentException($"Baseline alpha length ({autoAiBaselineAlpha.Length}) must equal width*height ({expectedLen}).", nameof(autoAiBaselineAlpha));
            }

            _initialAiAlpha = autoAiBaselineAlpha.ToArray();
        }
        else
        {
            _initialAiAlpha = initialAlpha.ToArray();
        }
    }

    public int Width { get; }
    public int Height { get; }
    public bool CanUndo => _strokeBeforeSnapshot is null && _undoStack.Count > 0;
    public bool CanRedo => _strokeBeforeSnapshot is null && _redoStack.Count > 0;
    public ReadOnlySpan<byte> AlphaSpan => _alpha;

    public byte[] GetAlphaCopy() => (byte[])_alpha.Clone();

    public void BeginStroke()
    {
        _strokeBeforeSnapshot = (byte[])_alpha.Clone();
        _strokeDirtyBounds = SKRectI.Empty;
        _hasStrokeChanges = false;
    }

    public SKRectI ApplyBrushSegment(
        float x0,
        float y0,
        float x1,
        float y1,
        float radiusPx,
        float softness,
        MaskBrushMode mode)
    {
        float r = Math.Clamp(radiusPx, 1f, Math.Max(Width, Height));
        float soft = Math.Clamp(softness, 0.05f, 1.0f);
        float innerR = r * (1.0f - soft);
        float targetAlpha = mode == MaskBrushMode.Erase ? 0f : 255f;

        float dx = x1 - x0;
        float dy = y1 - y0;
        float dist = MathF.Sqrt((dx * dx) + (dy * dy));
        float step = Math.Max(1.0f, r * 0.20f);
        int steps = Math.Max(1, (int)MathF.Ceiling(dist / step));

        SKRectI totalDirty = SKRectI.Empty;
        for (int s = 0; s <= steps; s++)
        {
            float t = steps == 0 ? 0f : (float)s / steps;
            float cx = x0 + (dx * t);
            float cy = y0 + (dy * t);

            int minX = Math.Max(0, (int)MathF.Floor(cx - r));
            int maxX = Math.Min(Width - 1, (int)MathF.Ceiling(cx + r));
            int minY = Math.Max(0, (int)MathF.Floor(cy - r));
            int maxY = Math.Min(Height - 1, (int)MathF.Ceiling(cy + r));

            if (minX > maxX || minY > maxY)
            {
                continue;
            }

            float rSq = r * r;
            bool dabModified = false;

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f - cy;
                int rowOffset = y * Width;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f - cx;
                    float dSq = (px * px) + (py * py);
                    if (dSq > rSq)
                    {
                        continue;
                    }

                    float d = MathF.Sqrt(dSq);
                    float weight;
                    if (d <= innerR)
                    {
                        weight = 1.0f;
                    }
                    else
                    {
                        float u = Math.Clamp((r - d) / Math.Max(0.001f, r - innerR), 0f, 1f);
                        weight = u * u * (3f - (2f * u));
                    }

                    int idx = rowOffset + x;
                    byte current = _alpha[idx];
                    byte updated = mode == MaskBrushMode.Erase
                        ? (byte)Math.Clamp((int)MathF.Round(Math.Min(current, 255f * (1f - weight))), 0, 255)
                        : (byte)Math.Clamp((int)MathF.Round(Math.Max(current, targetAlpha * weight)), 0, 255);

                    if (updated != current)
                    {
                        _alpha[idx] = updated;
                        dabModified = true;
                        _hasStrokeChanges = true;
                    }
                }
            }

            if (dabModified)
            {
                var dabRect = new SKRectI(minX, minY, maxX + 1, maxY + 1);
                totalDirty = totalDirty.IsEmpty ? dabRect : SKRectI.Union(totalDirty, dabRect);
            }
        }

        if (!totalDirty.IsEmpty)
        {
            _strokeDirtyBounds = _strokeDirtyBounds.IsEmpty ? totalDirty : SKRectI.Union(_strokeDirtyBounds, totalDirty);
        }

        return totalDirty;
    }

    public bool EndStroke()
    {
        byte[]? beforeFull = _strokeBeforeSnapshot;
        _strokeBeforeSnapshot = null;

        if (!_hasStrokeChanges || beforeFull is null || _strokeDirtyBounds.IsEmpty)
        {
            _strokeDirtyBounds = SKRectI.Empty;
            _hasStrokeChanges = false;
            return false;
        }

        MaskPatchDelta delta = CapturePatchDelta(_strokeDirtyBounds, beforeFull, _alpha);
        _strokeDirtyBounds = SKRectI.Empty;
        _hasStrokeChanges = false;

        PushUndoDelta(delta);
        return true;
    }

    public SKRectI? Undo()
    {
        if (!CanUndo)
        {
            return null;
        }

        MaskPatchDelta delta = _undoStack.Pop();
        ApplyPatch(delta.Bounds, delta.BeforePatch);
        _redoStack.Push(delta);
        return delta.Bounds;
    }

    public SKRectI? Redo()
    {
        if (!CanRedo)
        {
            return null;
        }

        MaskPatchDelta delta = _redoStack.Pop();
        ApplyPatch(delta.Bounds, delta.AfterPatch);
        _undoStack.Push(delta);
        return delta.Bounds;
    }

    public SKRectI? ResetToInitialAiMask()
    {
        int minX = Width;
        int minY = Height;
        int maxX = -1;
        int maxY = -1;

        for (int y = 0; y < Height; y++)
        {
            int row = y * Width;
            for (int x = 0; x < Width; x++)
            {
                int idx = row + x;
                if (_alpha[idx] != _initialAiAlpha[idx])
                {
                    if (x < minX) { minX = x; }
                    if (x > maxX) { maxX = x; }
                    if (y < minY) { minY = y; }
                    if (y > maxY) { maxY = y; }
                }
            }
        }

        if (maxX < minX || maxY < minY)
        {
            return null;
        }

        var bounds = new SKRectI(minX, minY, maxX + 1, maxY + 1);
        byte[] beforeFull = (byte[])_alpha.Clone();
        Array.Copy(_initialAiAlpha, _alpha, _alpha.Length);
        MaskPatchDelta delta = CapturePatchDelta(bounds, beforeFull, _alpha);
        PushUndoDelta(delta);
        return bounds;
    }

    public SKRectI? InvertAll()
    {
        var bounds = new SKRectI(0, 0, Width, Height);
        byte[] beforeFull = (byte[])_alpha.Clone();
        for (int i = 0; i < _alpha.Length; i++)
        {
            _alpha[i] = (byte)(255 - _alpha[i]);
        }

        MaskPatchDelta delta = CapturePatchDelta(bounds, beforeFull, _alpha);
        PushUndoDelta(delta);
        return bounds;
    }

    private void PushUndoDelta(MaskPatchDelta delta)
    {
        if (_undoStack.Count >= MaxUndoSteps)
        {
            MaskPatchDelta[] retained = _undoStack.Take(MaxUndoSteps - 1).Reverse().ToArray();
            _undoStack.Clear();
            foreach (MaskPatchDelta item in retained)
            {
                _undoStack.Push(item);
            }
        }

        _undoStack.Push(delta);
        _redoStack.Clear();
    }

    private MaskPatchDelta CapturePatchDelta(SKRectI bounds, byte[] beforeFull, byte[] afterFull)
    {
        int patchW = bounds.Width;
        int patchH = bounds.Height;
        byte[] beforePatch = new byte[patchW * patchH];
        byte[] afterPatch = new byte[patchW * patchH];

        for (int r = 0; r < patchH; r++)
        {
            int srcOffset = ((bounds.Top + r) * Width) + bounds.Left;
            int dstOffset = r * patchW;
            Array.Copy(beforeFull, srcOffset, beforePatch, dstOffset, patchW);
            Array.Copy(afterFull, srcOffset, afterPatch, dstOffset, patchW);
        }

        return new MaskPatchDelta(bounds, beforePatch, afterPatch);
    }

    private void ApplyPatch(SKRectI bounds, byte[] patch)
    {
        int patchW = bounds.Width;
        for (int r = 0; r < bounds.Height; r++)
        {
            int dstOffset = ((bounds.Top + r) * Width) + bounds.Left;
            int srcOffset = r * patchW;
            Array.Copy(patch, srcOffset, _alpha, dstOffset, patchW);
        }
    }

    private sealed record MaskPatchDelta(SKRectI Bounds, byte[] BeforePatch, byte[] AfterPatch);
}
