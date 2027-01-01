using System.Runtime.InteropServices;
using SkiaSharp;
using Ziwa.Domain.Math;
using Ziwa.Domain.Models;
using Ziwa.Domain.PrePress;
using Ziwa.Domain.Validation;
using Ziwa.Rendering.PrePress;

namespace Ziwa.Rendering.Export;

public static class TiledRasterRenderer
{
    public const int DefaultMaxSingleSurfaceEdgePx = 6000;
    public const int DefaultTileSizePx = 2048;

    public static (double BleedMm, double MarksMarginMm, double TotalWidthMm, double TotalHeightMm) ComputeExportMediaGeometry(
        PageModel page,
        bool includeBleed,
        bool includeCropMarks,
        bool includeRegistrationMarks)
    {
        ExportOutputDimensions dims = PrePressMediaMath.ComputeOutputDimensions(
            page,
            300.0,
            includeBleed,
            includeCropMarks,
            includeRegistrationMarks);
        return (dims.BleedMm, dims.MarksMarginMm, dims.TotalWidthMm, dims.TotalHeightMm);
    }

    public static bool RequiresTiledRender(
        int widthPx,
        int heightPx,
        int maxSingleSurfaceEdgePx = DefaultMaxSingleSurfaceEdgePx)
    {
        return widthPx > maxSingleSurfaceEdgePx || heightPx > maxSingleSurfaceEdgePx;
    }

    public static void RenderPageWithMarksOnMmCanvas(
        SKCanvas canvas,
        SceneRenderer renderer,
        PageModel page,
        double dpi,
        bool includeBleed,
        bool includeCropMarks,
        bool includeRegistrationMarks,
        bool includeCutContour,
        RenderQualityMode qualityMode = RenderQualityMode.PrintFullResolution,
        double cutContourOffsetMm = 0.0)
    {
        ArgumentNullException.ThrowIfNull(canvas);
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(page);
        SchemaValidator.AssertFinitePositive(dpi, nameof(dpi));

        (double bleedMm, double marksMm, _, _) = ComputeExportMediaGeometry(
            page,
            includeBleed,
            includeCropMarks,
            includeRegistrationMarks);

        int pageSave = canvas.Save();
        try
        {
            if (marksMm > 0.0)
            {
                canvas.Translate((float)marksMm, (float)marksMm);
            }

            var options = new RenderOptions(
                Dpi: dpi,
                QualityMode: qualityMode,
                IsPreScaledToMillimeters: true,
                IncludeBleed: includeBleed);

            renderer.RenderPage(canvas, page, options);
        }
        finally
        {
            canvas.RestoreToCount(pageSave);
        }

        if (includeCutContour || includeCropMarks || includeRegistrationMarks)
        {
            int marksSave = canvas.Save();
            try
            {
                double trimOriginMm = marksMm + bleedMm;
                if (trimOriginMm > 0.0)
                {
                    canvas.Translate((float)trimOriginMm, (float)trimOriginMm);
                }

                if (includeCutContour)
                {
                    PrintMarksAndCutContourRenderer.RenderCutContourOverlay(canvas, page, cutContourOffsetMm);
                }

                if (includeCropMarks || includeRegistrationMarks)
                {
                    PrintMarksAndCutContourRenderer.RenderCropAndRegistrationMarks(
                        canvas,
                        page,
                        includeCropMarks,
                        includeRegistrationMarks,
                        includeBleed);
                }
            }
            finally
            {
                canvas.RestoreToCount(marksSave);
            }
        }
    }

    public static byte[] RenderPageToRgbaBytes(
        SceneRenderer renderer,
        PageModel page,
        double dpi,
        bool includeBleed,
        bool includeCropMarks,
        bool includeRegistrationMarks,
        bool includeCutContour,
        SKColor clearColor,
        out int totalWidthPx,
        out int totalHeightPx,
        int maxSingleSurfaceEdgePx = DefaultMaxSingleSurfaceEdgePx,
        int tileSizePx = DefaultTileSizePx,
        CancellationToken cancellationToken = default,
        double cutContourOffsetMm = 0.0)
    {
        ArgumentNullException.ThrowIfNull(renderer);
        ArgumentNullException.ThrowIfNull(page);
        SchemaValidator.AssertFinitePositive(dpi, nameof(dpi));
        cancellationToken.ThrowIfCancellationRequested();

        tileSizePx = Math.Max(64, tileSizePx);

        (_, _, double totalWmm, double totalHmm) = ComputeExportMediaGeometry(
            page,
            includeBleed,
            includeCropMarks,
            includeRegistrationMarks);

        totalWidthPx = DomainMath.MmToPixelsRounded(totalWmm, dpi);
        totalHeightPx = DomainMath.MmToPixelsRounded(totalHmm, dpi);

        int totalStrideBytes = checked(totalWidthPx * 4);
        byte[] fullRgba = new byte[checked(totalStrideBytes * totalHeightPx)];
        var context = new RenderContext(
            Renderer: renderer,
            Page: page,
            Dpi: dpi,
            IncludeBleed: includeBleed,
            IncludeCropMarks: includeCropMarks,
            IncludeRegistrationMarks: includeRegistrationMarks,
            IncludeCutContour: includeCutContour,
            CutContourOffsetMm: cutContourOffsetMm,
            ClearColor: clearColor,
            PxPerMm: (float)DomainMath.PixelsPerMm(dpi),
            TotalWidthPx: totalWidthPx,
            TotalHeightPx: totalHeightPx,
            StrideBytes: totalStrideBytes,
            RgbaBuffer: fullRgba);

        if (!RequiresTiledRender(totalWidthPx, totalHeightPx, maxSingleSurfaceEdgePx))
        {
            RenderSingleSurface(context);
            return fullRgba;
        }

        RenderTiledSurfaces(context, tileSizePx, cancellationToken);
        return fullRgba;
    }

    private readonly record struct RenderContext(
        SceneRenderer Renderer,
        PageModel Page,
        double Dpi,
        bool IncludeBleed,
        bool IncludeCropMarks,
        bool IncludeRegistrationMarks,
        bool IncludeCutContour,
        double CutContourOffsetMm,
        SKColor ClearColor,
        float PxPerMm,
        int TotalWidthPx,
        int TotalHeightPx,
        int StrideBytes,
        byte[] RgbaBuffer);

    private readonly record struct TileRegion(int X, int Y, int Width, int Height);

    private static void RenderSingleSurface(RenderContext context)
    {
        var surfaceInfo = new SKImageInfo(context.TotalWidthPx, context.TotalHeightPx, SKColorType.Rgba8888, SKAlphaType.Premul);
        using SKSurface surface = SKSurface.Create(surfaceInfo)
            ?? throw new InvalidOperationException($"Unable to allocate SKSurface ({context.TotalWidthPx}x{context.TotalHeightPx}).");

        SKCanvas canvas = surface.Canvas;
        int saveCount = canvas.Save();
        try
        {
            canvas.Clear(context.ClearColor);
            canvas.Scale(context.PxPerMm, context.PxPerMm);
            RenderPageWithMarksOnMmCanvas(
                canvas,
                context.Renderer,
                context.Page,
                context.Dpi,
                context.IncludeBleed,
                context.IncludeCropMarks,
                context.IncludeRegistrationMarks,
                context.IncludeCutContour,
                cutContourOffsetMm: context.CutContourOffsetMm);
            canvas.Flush();
        }
        finally
        {
            canvas.RestoreToCount(saveCount);
        }

        var readInfo = new SKImageInfo(context.TotalWidthPx, context.TotalHeightPx, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        GCHandle handle = GCHandle.Alloc(context.RgbaBuffer, GCHandleType.Pinned);
        try
        {
            if (!surface.ReadPixels(readInfo, handle.AddrOfPinnedObject(), context.StrideBytes, 0, 0))
            {
                throw new InvalidOperationException("Failed to read pixels from SKSurface.");
            }
        }
        finally
        {
            handle.Free();
        }
    }

    private static void RenderTiledSurfaces(
        RenderContext context,
        int tileSizePx,
        CancellationToken cancellationToken)
    {
        int surfaceWidth = Math.Min(tileSizePx, context.TotalWidthPx);
        int surfaceHeight = Math.Min(tileSizePx, context.TotalHeightPx);
        var surfaceInfo = new SKImageInfo(surfaceWidth, surfaceHeight, SKColorType.Rgba8888, SKAlphaType.Premul);

        using SKSurface tileSurface = SKSurface.Create(surfaceInfo)
            ?? throw new InvalidOperationException($"Unable to allocate tile SKSurface ({surfaceWidth}x{surfaceHeight}).");

        byte[] tileBuffer = new byte[checked(surfaceWidth * surfaceHeight * 4)];
        GCHandle tileHandle = GCHandle.Alloc(tileBuffer, GCHandleType.Pinned);
        try
        {
            nint tilePtr = tileHandle.AddrOfPinnedObject();
            SKCanvas tileCanvas = tileSurface.Canvas;

            for (int tileY = 0; tileY < context.TotalHeightPx; tileY += tileSizePx)
            {
                int tileH = Math.Min(tileSizePx, context.TotalHeightPx - tileY);
                for (int tileX = 0; tileX < context.TotalWidthPx; tileX += tileSizePx)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    int tileW = Math.Min(tileSizePx, context.TotalWidthPx - tileX);
                    var tile = new TileRegion(tileX, tileY, tileW, tileH);
                    RenderTile(context, tileCanvas, tile);
                    CopyTileToBuffer(tileSurface, tileBuffer, tilePtr, context, tile);
                }
            }
        }
        finally
        {
            tileHandle.Free();
        }
    }

    private static void RenderTile(RenderContext context, SKCanvas tileCanvas, TileRegion tile)
    {
        int tileSave = tileCanvas.Save();
        try
        {
            tileCanvas.Clear(context.ClearColor);
            tileCanvas.Translate(-tile.X, -tile.Y);
            tileCanvas.Scale(context.PxPerMm, context.PxPerMm);
            RenderPageWithMarksOnMmCanvas(
                tileCanvas,
                context.Renderer,
                context.Page,
                context.Dpi,
                context.IncludeBleed,
                context.IncludeCropMarks,
                context.IncludeRegistrationMarks,
                context.IncludeCutContour,
                cutContourOffsetMm: context.CutContourOffsetMm);
            tileCanvas.Flush();
        }
        finally
        {
            tileCanvas.RestoreToCount(tileSave);
        }
    }

    private static void CopyTileToBuffer(
        SKSurface tileSurface,
        byte[] tileBuffer,
        nint tilePtr,
        RenderContext context,
        TileRegion tile)
    {
        var tileReadInfo = new SKImageInfo(tile.Width, tile.Height, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        int tileRowBytes = tile.Width * 4;
        if (!tileSurface.ReadPixels(tileReadInfo, tilePtr, tileRowBytes, 0, 0))
        {
            throw new InvalidOperationException($"Failed to read pixels from tile SKSurface ({tile.Width}x{tile.Height} at {tile.X},{tile.Y}).");
        }

        for (int y = 0; y < tile.Height; y++)
        {
            int srcOffset = y * tileRowBytes;
            int dstOffset = ((tile.Y + y) * context.StrideBytes) + (tile.X * 4);
            tileBuffer.AsSpan(srcOffset, tileRowBytes).CopyTo(context.RgbaBuffer.AsSpan(dstOffset, tileRowBytes));
        }
    }
}
