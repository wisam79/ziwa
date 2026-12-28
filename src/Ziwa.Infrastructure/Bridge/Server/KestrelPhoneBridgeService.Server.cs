using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Bridge;
using Ziwa.Domain.Primitives;

namespace Ziwa.Infrastructure.Bridge;

public sealed partial class KestrelPhoneBridgeService
{
    private async Task<(WebApplication App, int Port)> StartKestrelListenerAsync(
        string bindIp,
        CancellationToken cancellationToken)
    {
        int preferredPort = _options.PreferredPort;
        var candidates = new List<(IPAddress Ip, int Port)>();

        if (IPAddress.TryParse(bindIp, out IPAddress? parsedIp))
        {
            candidates.Add((parsedIp, preferredPort));
            if (!_options.BindLoopbackOnly && !IPAddress.IsLoopback(parsedIp) && preferredPort > 0)
            {
                candidates.Add((IPAddress.Any, preferredPort));
            }

            if (preferredPort != 0)
            {
                candidates.Add((parsedIp, 0));
            }
        }
        else
        {
            candidates.Add((IPAddress.Loopback, preferredPort));
            if (preferredPort != 0)
            {
                candidates.Add((IPAddress.Loopback, 0));
            }
        }

        Exception? lastException = null;
        foreach ((IPAddress ip, int port) in candidates)
        {
            WebApplication? app = null;
            try
            {
                app = BuildKestrelWebApp(ip, port);
                await app.StartAsync(cancellationToken).ConfigureAwait(false);

                IServerAddressesFeature? addrFeature = app.Services
                    .GetRequiredService<IServer>()
                    .Features
                    .Get<IServerAddressesFeature>();
                string? boundAddress = addrFeature?.Addresses.FirstOrDefault();
                if (!string.IsNullOrWhiteSpace(boundAddress) && Uri.TryCreate(boundAddress, UriKind.Absolute, out Uri? boundUri))
                {
                    return (app, boundUri.Port);
                }

                await app.StopAsync(CancellationToken.None).ConfigureAwait(false);
                await app.DisposeAsync().ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastException = ex;
                if (app is not null)
                {
                    await app.DisposeAsync().ConfigureAwait(false);
                }
            }
        }

        throw new InvalidOperationException("تعذر بدء خادم جسر الهاتف المحلي على أي منفذ متاح.", lastException);
    }

    private WebApplication BuildKestrelWebApp(IPAddress bindIp, int port)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = _options.MaxUploadBytes;
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
            kestrel.Listen(bindIp, port);
        });
        builder.Services.Configure<FormOptions>(form =>
        {
            form.MultipartBodyLengthLimit = _options.MaxUploadBytes;
            form.MemoryBufferThreshold = 10 * 1024 * 1024;
        });

        WebApplication app = builder.Build();
        app.MapGet("/", HandleMobilePageAsync);
        app.MapGet("/cam", HandleMobilePageAsync);
        app.MapGet("/ping", HandlePingAsync);
        app.MapGet("/manifest.json", HandleManifestAsync);
        app.MapPost("/upload", HandleUploadAsync);
        app.MapPost("/api/upload", HandleUploadAsync);
        return app;
    }

    private static Task HandleMobilePageAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "text/html; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store, no-cache, must-revalidate, max-age=0";
        context.Response.Headers.Pragma = "no-cache";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        context.Response.Headers["Content-Security-Policy"] =
            "default-src 'self' 'unsafe-inline'; img-src 'self' blob: data:; connect-src 'self';";
        return context.Response.Body.WriteAsync(EmbeddedCameraPageHtml.Value, context.RequestAborted).AsTask();
    }

    private static Task HandlePingAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.Headers.CacheControl = "no-store";
        return context.Response.WriteAsJsonAsync(new
        {
            status = "ok",
            time = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        }, context.RequestAborted);
    }

    private static Task HandleManifestAsync(HttpContext context)
    {
        context.Response.StatusCode = StatusCodes.Status200OK;
        context.Response.ContentType = "application/manifest+json; charset=utf-8";
        context.Response.Headers.CacheControl = "public, max-age=86400";
        return context.Response.WriteAsJsonAsync(new
        {
            name = "Ziwa Studio Camera",
            short_name = "Ziwa Cam",
            start_url = "/cam",
            display = "standalone",
            orientation = "portrait",
            background_color = "#090b10",
            theme_color = "#090b10",
        }, context.RequestAborted);
    }

    private async Task HandleUploadAsync(HttpContext context)
    {
        long capturedGeneration = Interlocked.Read(ref _generation);
        if (!TokenMatches(context.Request))
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status401Unauthorized, "Unauthorized: invalid session token").ConfigureAwait(false);
            return;
        }

        IHttpMaxRequestBodySizeFeature? bodyLimitFeature = context.Features.Get<IHttpMaxRequestBodySizeFeature>();
        if (bodyLimitFeature is { IsReadOnly: false })
        {
            bodyLimitFeature.MaxRequestBodySize = _options.MaxUploadBytes;
        }

        if (context.Request.ContentLength is long contentLength && contentLength > _options.MaxUploadBytes)
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload too large").ConfigureAwait(false);
            return;
        }

        byte[] payloadBytes;
        string? fileName = null;

        try
        {
            if (context.Request.HasFormContentType)
            {
                IFormCollection form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
                IFormFile? formFile = form.Files.GetFile("photo") ?? form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
                if (formFile is null || formFile.Length <= 0)
                {
                    await WriteRejectResponseAsync(context, StatusCodes.Status400BadRequest, "Missing photo file in request").ConfigureAwait(false);
                    return;
                }

                if (formFile.Length > _options.MaxUploadBytes)
                {
                    await WriteRejectResponseAsync(context, StatusCodes.Status413PayloadTooLarge, "File exceeds max upload size").ConfigureAwait(false);
                    return;
                }

                fileName = Path.GetFileNameWithoutExtension(formFile.FileName);
                await using Stream fileStream = formFile.OpenReadStream();
                (bool withinLimit, byte[]? readBytes) = await ReadBoundedBytesAsync(
                    fileStream,
                    _options.MaxUploadBytes,
                    context.RequestAborted).ConfigureAwait(false);

                if (!withinLimit || readBytes is null)
                {
                    await WriteRejectResponseAsync(context, StatusCodes.Status413PayloadTooLarge, "File exceeds max upload size").ConfigureAwait(false);
                    return;
                }

                payloadBytes = readBytes;
            }
            else
            {
                (bool withinLimit, byte[]? readBytes) = await ReadBoundedBytesAsync(
                    context.Request.Body,
                    _options.MaxUploadBytes,
                    context.RequestAborted).ConfigureAwait(false);

                if (!withinLimit || readBytes is null)
                {
                    await WriteRejectResponseAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload exceeds max upload size").ConfigureAwait(false);
                    return;
                }

                payloadBytes = readBytes;
            }
        }
        catch (BadHttpRequestException ex) when (ex.StatusCode == StatusCodes.Status413PayloadTooLarge)
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload exceeds max upload size").ConfigureAwait(false);
            return;
        }
        catch (InvalidDataException ex) when (ex.Message.Contains("length limit", StringComparison.OrdinalIgnoreCase))
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status413PayloadTooLarge, "Payload exceeds max upload size").ConfigureAwait(false);
            return;
        }
        catch (BadHttpRequestException)
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status400BadRequest, "Malformed upload payload").ConfigureAwait(false);
            return;
        }
        catch (InvalidDataException)
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status400BadRequest, "Malformed multipart payload").ConfigureAwait(false);
            return;
        }

        if (payloadBytes.Length == 0)
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status400BadRequest, "Empty upload payload").ConfigureAwait(false);
            return;
        }

        if (!IsSupportedImageMagicBytes(payloadBytes))
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status415UnsupportedMediaType, "Invalid content type: only images are accepted").ConfigureAwait(false);
            return;
        }

        if (!TryDecodeImageBounds(payloadBytes, out int widthPx, out int heightPx))
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status400BadRequest, "Corrupt or unreadable image payload").ConfigureAwait(false);
            return;
        }

        if (!GenerationMatches(capturedGeneration))
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status503ServiceUnavailable, "Session ended during upload").ConfigureAwait(false);
            return;
        }

        AssetId assetId = _assetStore.RegisterAsset(payloadBytes);
        DateTimeOffset now = DateTimeOffset.UtcNow;

        bool committed = TryRecordPhotoArrival(
            capturedGeneration,
            new PhoneBridgeReceivedPhoto(assetId, widthPx, heightPx, PhoneBridgePhotoSource.LocalLan, now, fileName),
            now,
            out PhoneBridgeStatus? updatedStatus);

        if (!committed)
        {
            await WriteRejectResponseAsync(context, StatusCodes.Status503ServiceUnavailable, "Session ended during upload").ConfigureAwait(false);
            return;
        }

        if (updatedStatus is not null)
        {
            StatusChanged?.Invoke(updatedStatus);
        }

        context.Response.StatusCode = StatusCodes.Status200OK;
        await context.Response.WriteAsJsonAsync(new
        {
            status = "success",
            assetId = assetId.Value,
            width = widthPx,
            height = heightPx,
        }, context.RequestAborted).ConfigureAwait(false);
    }

    private static async Task WriteRejectResponseAsync(HttpContext context, int statusCode, string message)
    {
        context.Response.StatusCode = statusCode;
        context.Response.Headers.Connection = "close";
        await context.Response.WriteAsync(message, context.RequestAborted).ConfigureAwait(false);
        await context.Response.CompleteAsync().ConfigureAwait(false);
    }

    private bool TokenMatches(HttpRequest request)
    {
        string? candidate = request.Headers["X-Bridge-Token"].FirstOrDefault();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            candidate = request.Query["token"].FirstOrDefault();
        }

        string activeToken;
        lock (_stateSync)
        {
            activeToken = _sessionToken;
        }

        return PhoneBridgeTokenValidator.FixedTimeEquals(candidate, activeToken);
    }
}
