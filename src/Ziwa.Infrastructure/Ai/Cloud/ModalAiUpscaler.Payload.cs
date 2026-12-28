using System.Net;
using System.Text.Json;
using SkiaSharp;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Ai;

namespace Ziwa.Infrastructure.Ai;

public sealed partial class ModalAiUpscaler
{
    private static PreparedUploadPayload PrepareUploadPayload(byte[] encodedSourceBytes, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        using SKBitmap normalized = AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(encodedSourceBytes);
        int width = normalized.Width;
        int height = normalized.Height;
        long pixelCount = (long)width * height;
        long maxPixels = (long)CloudAiOptions.MaxInputSidePx * CloudAiOptions.MaxInputSidePx;

        if (width <= 0 || height <= 0 || width > CloudAiOptions.MaxInputSidePx || height > CloudAiOptions.MaxInputSidePx || pixelCount > maxPixels)
        {
            throw new CloudAiException(
                CloudAiErrorCode.DimensionsTooLarge,
                $"الحد الأقصى للصورة المرسلة للترميم السحابي هو {CloudAiOptions.MaxInputSidePx}×{CloudAiOptions.MaxInputSidePx} بكسل حفاظاً على تكبير 2x");
        }

        ct.ThrowIfCancellationRequested();

        bool hasTransparency = DetectTransparencyAndOptionallyCaptureAlpha(normalized, out byte[]? alphaChannel);
        using SKImage image = SKImage.FromBitmap(normalized);
        SKEncodedImageFormat format = hasTransparency ? SKEncodedImageFormat.Png : SKEncodedImageFormat.Jpeg;
        int quality = hasTransparency ? 100 : 92;
        using SKData encoded = image.Encode(format, quality)
            ?? throw new CloudAiException(CloudAiErrorCode.InvalidInput, "تعذر ترميز الصورة لإرسالها للخادم السحابي");

        byte[] payloadBytes = encoded.ToArray();
        if (payloadBytes.Length > CloudAiOptions.MaxInputDecodedBytes)
        {
            throw new CloudAiException(CloudAiErrorCode.PayloadTooLarge, "حجم الصورة يتجاوز الحد الأقصى المسموح به للترميم السحابي (15 MiB)");
        }

        string base64 = Convert.ToBase64String(payloadBytes);
        if (base64.Length > CloudAiOptions.MaxBase64Chars)
        {
            throw new CloudAiException(CloudAiErrorCode.PayloadTooLarge, "حجم الصورة المرمّزة يتجاوز الحد المسموح به (20 MiB)");
        }

        string mimeType = hasTransparency ? "image/png" : "image/jpeg";
        return new PreparedUploadPayload(width, height, payloadBytes.Length, $"data:{mimeType};base64,{base64}", alphaChannel);
    }

    private static string BuildEnhanceRequestJson(string imageDataUrl, int dailyLimit, string requestId, double fidelity) =>
        JsonSerializer.Serialize(new { image = imageDataUrl, dailyLimit, requestId, fidelity });

    private static async Task<byte[]> ReadBoundedResponseBytesAsync(
        HttpResponseMessage response,
        CancellationToken ct,
        int maxBytes = CloudAiOptions.MaxResponseBytes)
    {
        if (response.Content.Headers.ContentLength is long declaredLength && declaredLength > maxBytes)
        {
            throw new CloudAiException(CloudAiErrorCode.PayloadTooLarge, "حجم استجابة الخادم السحابي يتجاوز الحد الآمن (50 MiB)");
        }

        await using Stream stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        int totalRead = 0;

        while (true)
        {
            int read = await stream.ReadAsync(chunk, ct);
            if (read == 0) { break; }
            totalRead += read;
            if (totalRead > maxBytes)
            {
                throw new CloudAiException(CloudAiErrorCode.PayloadTooLarge, "حجم استجابة الخادم السحابي يتجاوز الحد الآمن (50 MiB)");
            }

            buffer.Write(chunk, 0, read);
        }

        if (response.Content.Headers.ContentLength is long expected && totalRead != expected)
        {
            throw new CloudAiException(CloudAiErrorCode.NetworkOrServerError, "انقطعت استجابة خادم الترميم السحابي قبل اكتمالها");
        }

        return buffer.ToArray();
    }

    private static CloudAiException MapModalHttpFailure(HttpStatusCode statusCode, byte[] responseBytes)
    {
        string? serverError = TryExtractJsonStringProperty(responseBytes, "error");
        string suffix = !string.IsNullOrWhiteSpace(serverError) ? $": {serverError}" : string.Empty;

        return statusCode switch
        {
            HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden => new CloudAiException(
                CloudAiErrorCode.Unauthorized,
                $"طلب غير مصرح به: الجلسة منتهية أو غير صالحة{(suffix.Length > 0 ? $" ({serverError})" : string.Empty)}"),
            HttpStatusCode.Conflict => new CloudAiException(
                CloudAiErrorCode.DuplicateRequestConflict,
                $"طلب مكرر (409 Conflict): تمت معالجة هذا المعرّف مسبقاً لحماية رصيدك{suffix}"),
            HttpStatusCode.RequestEntityTooLarge => new CloudAiException(
                CloudAiErrorCode.PayloadTooLarge,
                $"حجم الصورة أو الطلب يتجاوز الحد المسموح به على الخادم (413){suffix}"),
            HttpStatusCode.TooManyRequests => new CloudAiException(
                CloudAiErrorCode.QuotaExceeded,
                !string.IsNullOrWhiteSpace(serverError) ? serverError! : "تم الوصول للحد اليومي المسموح به لاستخدام الذكاء الاصطناعي السحابي"),
            HttpStatusCode.NotFound => new CloudAiException(
                CloudAiErrorCode.EndpointNotFound,
                "تعذر العثور على نقطة النهاية للترميم السحابي (404 Not Found)"),
            HttpStatusCode.ServiceUnavailable => new CloudAiException(
                CloudAiErrorCode.ServiceUnavailable,
                $"خدمة التحقق من الحصة أو الخادم السحابي غير متاحة مؤقتاً (503){suffix}"),
            _ => new CloudAiException(
                CloudAiErrorCode.NetworkOrServerError,
                $"فشل خادم الترميم السحابي ({(int)statusCode}){suffix}"),
        };
    }

    private static ParsedModalSuccessResponse ParseModalSuccessResponse(byte[] responseBytes)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBytes);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                throw new CloudAiException(CloudAiErrorCode.NetworkOrServerError, "استجابة خادم الترميم ليست كائن JSON صالحاً");
            }

            if (root.TryGetProperty("usage_recorded", out JsonElement usageRecordedEl) && usageRecordedEl.ValueKind == JsonValueKind.False)
            {
                throw new CloudAiException(CloudAiErrorCode.UnrecordedUsage, "تعذر توثيق استهلاك حصة الترميم السحابي في قاعدة البيانات — لم يتم تطبيق النتيجة");
            }

            if (root.TryGetProperty("success", out JsonElement successEl) && successEl.ValueKind == JsonValueKind.False)
            {
                string? err = TryExtractJsonStringProperty(root, "error");
                throw new CloudAiException(CloudAiErrorCode.NetworkOrServerError, string.IsNullOrWhiteSpace(err) ? "أفاد الخادم السحابي بفشل عملية الترميم" : err);
            }

            string? errField = TryExtractJsonStringProperty(root, "error");
            if (!string.IsNullOrWhiteSpace(errField))
            {
                throw new CloudAiException(CloudAiErrorCode.NetworkOrServerError, errField);
            }

            byte[] decodedImageBytes = DecodeResponseImageDataUrl(TryExtractJsonStringProperty(root, "image"));
            double? execSec = root.TryGetProperty("execution_seconds", out JsonElement execEl) && execEl.TryGetDouble(out double d) ? d : null;
            string? requestId = TryExtractJsonStringProperty(root, "request_id");
            int? usedToday = root.TryGetProperty("used_today", out JsonElement usedEl) && usedEl.TryGetInt32(out int u) ? u : null;
            int? dailyLimit = root.TryGetProperty("daily_limit", out JsonElement limEl) && limEl.TryGetInt32(out int lim) ? lim : null;

            return new ParsedModalSuccessResponse(decodedImageBytes, execSec, requestId, usedToday, dailyLimit);
        }
        catch (JsonException ex)
        {
            throw new CloudAiException(CloudAiErrorCode.NetworkOrServerError, "استجابة JSON من خادم الترميم غير صالحة", ex);
        }
    }

    private static byte[] DecodeResponseImageDataUrl(string? payload)
    {
        if (string.IsNullOrWhiteSpace(payload))
        {
            throw new CloudAiException(CloudAiErrorCode.InvalidInput, "رد الخادم السحابي يفتقر لبيانات الصورة المرمّمة");
        }

        string base64Part = payload;
        if (payload.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            int commaIdx = payload.IndexOf(',');
            if (commaIdx <= 0) { throw new CloudAiException(CloudAiErrorCode.InvalidInput, "تنسيق data URL للصورة المستلمة غير صالح"); }

            string header = payload[..commaIdx];
            if (!header.Equals("data:image/png;base64", StringComparison.OrdinalIgnoreCase) &&
                !header.Equals("data:image/jpeg;base64", StringComparison.OrdinalIgnoreCase))
            {
                throw new CloudAiException(CloudAiErrorCode.InvalidInput, "نوع الصورة المستلمة من الخادم السحابي غير مدعوم");
            }

            base64Part = payload[(commaIdx + 1)..];
        }

        if (base64Part.Length == 0 || base64Part.IndexOfAny(['\r', '\n']) >= 0)
        {
            throw new CloudAiException(CloudAiErrorCode.InvalidInput, "ترميز base64 للصورة المستلمة غير صالح");
        }

        byte[] decoded;
        try { decoded = Convert.FromBase64String(base64Part); }
        catch (FormatException ex) { throw new CloudAiException(CloudAiErrorCode.InvalidInput, "فشل فك ترميز base64 للصورة المرمّمة", ex); }

        if (decoded.Length == 0 || decoded.Length > CloudAiOptions.MaxResponseBytes)
        {
            throw new CloudAiException(CloudAiErrorCode.PayloadTooLarge, "حجم الصورة المستلمة يتجاوز الحد المسموح به");
        }

        return decoded;
    }

    private FinalizedOutputAsset FinalizeAndRegisterOutput(byte[] decodedImageBytes, PreparedUploadPayload prepared, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using (SKData codecData = SKData.CreateCopy(decodedImageBytes))
        using (SKCodec? codec = SKCodec.Create(codecData))
        {
            if (codec is null)
            {
                throw new CloudAiException(CloudAiErrorCode.InvalidInput, "الصورة المعادة من الخادم ليست ملفاً نقطياً صالحاً");
            }

            int outW = codec.Info.Width;
            int outH = codec.Info.Height;
            if (outW <= 0 || outH <= 0 || outW > CloudAiOptions.MaxOutputSidePx || outH > CloudAiOptions.MaxOutputSidePx)
            {
                throw new CloudAiException(CloudAiErrorCode.InvalidInput, $"أبعاد الصورة المعادة تتجاوز الحد الأقصى ({CloudAiOptions.MaxOutputSidePx}×{CloudAiOptions.MaxOutputSidePx})");
            }
        }

        ct.ThrowIfCancellationRequested();
        using SKBitmap outputBitmap = AlphaMaskCompositor.DecodeNormalizedBytesToBitmap(decodedImageBytes);
        byte[] finalBytes = decodedImageBytes;
        if (prepared.OriginalAlphaChannel is not null && !BitmapHasTransparency(outputBitmap))
        {
            finalBytes = ApplyPreservedTransparencyToPngBytes(outputBitmap, prepared.OriginalAlphaChannel, prepared.WidthPx, prepared.HeightPx, ct);
        }

        ct.ThrowIfCancellationRequested();
        AssetId assetId = _assetStore.RegisterAsset(finalBytes);
        return new FinalizedOutputAsset(assetId, outputBitmap.Width, outputBitmap.Height);
    }

    private static bool DetectTransparencyAndOptionallyCaptureAlpha(SKBitmap rgbaBitmap, out byte[]? alphaChannel)
    {
        bool hasAlpha = BitmapHasTransparency(rgbaBitmap);
        alphaChannel = hasAlpha ? AlphaMaskCompositor.ExtractAlphaChannel(rgbaBitmap) : null;
        return hasAlpha;
    }

    private static bool BitmapHasTransparency(SKBitmap rgbaBitmap)
    {
        ReadOnlySpan<byte> pixels = rgbaBitmap.GetPixelSpan();
        int width = rgbaBitmap.Width;
        int height = rgbaBitmap.Height;
        int rowBytes = rgbaBitmap.RowBytes;
        for (int y = 0; y < height; y++)
        {
            int rowStart = y * rowBytes;
            for (int x = 0; x < width; x++)
            {
                if (pixels[rowStart + (x * 4) + 3] < 255) { return true; }
            }
        }

        return false;
    }

    private static byte[] ApplyPreservedTransparencyToPngBytes(
        SKBitmap opaqueOutputBitmap,
        byte[] sourceAlpha,
        int sourceWidth,
        int sourceHeight,
        CancellationToken ct)
    {
        int outW = opaqueOutputBitmap.Width;
        int outH = opaqueOutputBitmap.Height;
        using var maskSrc = new SKBitmap(new SKImageInfo(sourceWidth, sourceHeight, SKColorType.Rgba8888, SKAlphaType.Unpremul));
        IntPtr maskPtr = maskSrc.GetPixels();
        int maskRowBytes = maskSrc.RowBytes;
        byte[] whiteRow = new byte[sourceWidth * 4];
        for (int y = 0; y < sourceHeight; y++)
        {
            ct.ThrowIfCancellationRequested();
            int alphaOffset = y * sourceWidth;
            for (int x = 0; x < sourceWidth; x++)
            {
                int idx = x * 4;
                whiteRow[idx] = 255;
                whiteRow[idx + 1] = 255;
                whiteRow[idx + 2] = 255;
                whiteRow[idx + 3] = sourceAlpha[alphaOffset + x];
            }

            System.Runtime.InteropServices.Marshal.Copy(whiteRow, 0, IntPtr.Add(maskPtr, y * maskRowBytes), whiteRow.Length);
        }

        maskSrc.NotifyPixelsChanged();
        using var composed = new SKBitmap(new SKImageInfo(outW, outH, SKColorType.Rgba8888, SKAlphaType.Premul));
        using (var canvas = new SKCanvas(composed))
        {
            canvas.Clear(SKColors.Transparent);
            canvas.DrawBitmap(opaqueOutputBitmap, 0f, 0f);
            using var dstInPaint = new SKPaint { BlendMode = SKBlendMode.DstIn, FilterQuality = SKFilterQuality.High, IsAntialias = true };
            canvas.DrawBitmap(maskSrc, new SKRect(0f, 0f, outW, outH), dstInPaint);
        }

        ct.ThrowIfCancellationRequested();
        using SKImage image = SKImage.FromBitmap(composed);
        using SKData png = image.Encode(SKEncodedImageFormat.Png, 100);
        return png.ToArray();
    }

    private static string? TryExtractJsonStringProperty(byte[] jsonBytes, string propertyName)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonBytes);
            return TryExtractJsonStringProperty(doc.RootElement, propertyName);
        }
        catch { return null; }
    }

    private static string? TryExtractJsonStringProperty(JsonElement obj, string propertyName) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(propertyName, out JsonElement prop) && prop.ValueKind == JsonValueKind.String
            ? prop.GetString()
            : null;
}
