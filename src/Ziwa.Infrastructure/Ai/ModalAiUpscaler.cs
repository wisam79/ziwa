using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Ai;
using Ziwa.Domain.Primitives;
using Ziwa.Rendering.Assets;

namespace Ziwa.Infrastructure.Ai;

public sealed partial class ModalAiUpscaler : IModalAiUpscaler, IDisposable
{
    private readonly AssetStore _assetStore;
    private readonly CloudAiOptions _options;
    private readonly HttpClient _httpClient;
    private readonly bool _ownsHttpClient;
    private bool _disposed;

    public ModalAiUpscaler(AssetStore assetStore, CloudAiOptions? options = null)
    {
        _assetStore = assetStore;
        _options = options ?? new CloudAiOptions();
        _httpClient = _options.CustomHttpHandler is not null
            ? new HttpClient(_options.CustomHttpHandler, disposeHandler: false)
            : new HttpClient(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) });
        _ownsHttpClient = true;
        _httpClient.Timeout = Timeout.InfiniteTimeSpan;
    }

    public async Task<CloudUpscaleResult> EnhanceImageAsync(
        AssetId sourceAssetId,
        CloudAuthSessionSnapshot session,
        double fidelity = 0.7,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (sourceAssetId.IsEmpty)
        {
            throw new CloudAiException(CloudAiErrorCode.InvalidInput, "الصورة المحددة غير صالحة للترميم السحابي");
        }

        if (session is null || string.IsNullOrWhiteSpace(session.AccessToken))
        {
            throw new CloudAiException(CloudAiErrorCode.Unauthenticated, "تسجيل الدخول مطلوب لاستخدام ميزة الترميم السحابي");
        }

        cancellationToken.ThrowIfCancellationRequested();
        if (!_assetStore.TryGetEncodedBytes(sourceAssetId, out byte[]? encodedSourceBytes) || encodedSourceBytes is null)
        {
            throw new CloudAiException(CloudAiErrorCode.InvalidInput, "تعذر العثور على بيانات الصورة المصدر للترميم السحابي");
        }

        TimeSpan budget = _options.RequestTimeout > TimeSpan.Zero ? _options.RequestTimeout : CloudAiOptions.DefaultTimeout;
        using var timeoutCts = new CancellationTokenSource(budget);
        using var budgetCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        CancellationToken budgetCt = budgetCts.Token;
        var stopwatch = Stopwatch.StartNew();

        try
        {
            PreparedUploadPayload prepared = await Task.Run(() => PrepareUploadPayload(encodedSourceBytes, budgetCt), budgetCt);
            CloudAiQuotaSnapshot? precheckQuota = await TryCheckSupabaseQuotaPrecheckAsync(session, prepared.EncodedByteLength, budgetCt);

            string requestId = GenerateCryptographicUuidV4();
            double clampedFidelity = Math.Clamp(double.IsFinite(fidelity) ? fidelity : 0.7, 0.1, 1.0);
            int planDailyLimit = CloudAiQuotaPolicy.GetPlanDailyLimit(session.Plan);
            byte[] requestBytes = Encoding.UTF8.GetBytes(BuildEnhanceRequestJson(prepared.DataUrl, planDailyLimit, requestId, clampedFidelity));
            if (requestBytes.Length > CloudAiOptions.MaxRequestJsonBytes)
            {
                throw new CloudAiException(CloudAiErrorCode.PayloadTooLarge, "حجم طلب الصورة يتجاوز الحد الآمن للإرسال (30 MiB)");
            }

            Uri modalUri = _options.ResolveValidatedModalEndpointUri();
            using var request = new HttpRequestMessage(HttpMethod.Post, modalUri);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken.Trim());
            request.Headers.TryAddWithoutValidation("Idempotency-Key", requestId);
            request.Headers.TryAddWithoutValidation("X-Request-Id", requestId);
            request.Headers.TryAddWithoutValidation("User-Agent", "ZiwaStudio-Desktop/1.0.0");
            request.Content = new ByteArrayContent(requestBytes);
            request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json") { CharSet = "utf-8" };

            using HttpResponseMessage response = await _httpClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, budgetCt);
            byte[] responseBytes = await ReadBoundedResponseBytesAsync(response, budgetCt);
            if (!response.IsSuccessStatusCode)
            {
                throw MapModalHttpFailure(response.StatusCode, responseBytes);
            }

            ParsedModalSuccessResponse parsed = ParseModalSuccessResponse(responseBytes);
            FinalizedOutputAsset outputAsset = await Task.Run(() => FinalizeAndRegisterOutput(parsed.DecodedImageBytes, prepared, budgetCt), budgetCt);
            stopwatch.Stop();

            CloudAiQuotaSnapshot? resolvedQuota = ResolveServerQuotaSnapshot(parsed.UsedToday, parsed.DailyLimit, precheckQuota, session.UserIdentifier);
            double execSeconds = parsed.ExecutionSeconds is double s && double.IsFinite(s) && s >= 0 ? s : Math.Round(stopwatch.Elapsed.TotalSeconds, 2);

            return new CloudUpscaleResult(
                outputAsset.AssetId,
                prepared.WidthPx,
                prepared.HeightPx,
                outputAsset.WidthPx,
                outputAsset.HeightPx,
                execSeconds,
                string.IsNullOrWhiteSpace(parsed.RequestId) ? requestId : parsed.RequestId,
                resolvedQuota);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        catch (OperationCanceledException ex) when (timeoutCts.IsCancellationRequested)
        {
            throw new CloudAiException(
                CloudAiErrorCode.Timeout,
                "انتهت مهلة الترميم السحابي (180 ثانية)؛ قد تكون الحصة قد حُجزت على الخادم — تحقق من رصيدك قبل إعادة المحاولة",
                ex);
        }
        catch (CloudAiException)
        {
            throw;
        }
        catch (HttpRequestException ex)
        {
            throw new CloudAiException(CloudAiErrorCode.NetworkOrServerError, "تعذر الاتصال بخادم الترميم السحابي (Modal CPU) — تحقق من اتصال الإنترنت", ex);
        }
    }

    public static string GenerateCryptographicUuidV4()
    {
        Span<byte> bytes = stackalloc byte[16];
        RandomNumberGenerator.Fill(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);

        return string.Create(36, bytes.ToArray(), static (chars, b) =>
        {
            ReadOnlySpan<char> hex = "0123456789abcdef";
            int pos = 0;
            for (int i = 0; i < 16; i++)
            {
                if (i is 4 or 6 or 8 or 10) { chars[pos++] = '-'; }
                chars[pos++] = hex[b[i] >> 4];
                chars[pos++] = hex[b[i] & 0x0F];
            }
        });
    }

    private async Task<CloudAiQuotaSnapshot?> TryCheckSupabaseQuotaPrecheckAsync(
        CloudAuthSessionSnapshot session,
        int imageByteLength,
        CancellationToken budgetCt)
    {
        Uri? supabaseBaseUri = _options.ResolveValidatedSupabaseBaseUri();
        if (supabaseBaseUri is null || !Guid.TryParse(session.UserId, out Guid userGuid)) { return null; }

        Uri rpcUri = new(supabaseBaseUri, "/rest/v1/rpc/check_and_record_ai_usage");
        string rpcJson = JsonSerializer.Serialize(new
        {
            p_user_id = userGuid.ToString("D"),
            p_daily_limit = 0,
            p_image_bytes = (long)imageByteLength,
            p_exec_seconds = 0,
            p_cost_usd = 0,
            p_check_only = true,
        });

        using var rpcTimeoutCts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(budgetCt, rpcTimeoutCts.Token);
        using var req = new HttpRequestMessage(HttpMethod.Post, rpcUri);
        req.Headers.TryAddWithoutValidation("apikey", _options.SupabasePublishableKey);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken.Trim());
        req.Content = new StringContent(rpcJson, Encoding.UTF8, "application/json");

        try
        {
            using HttpResponseMessage resp = await _httpClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, linkedCts.Token);
            byte[] rawBody = await ReadBoundedResponseBytesAsync(resp, linkedCts.Token, maxBytes: 64 * 1024);

            if (!resp.IsSuccessStatusCode)
            {
                string? rpcMessage = TryExtractJsonStringProperty(rawBody, "message");
                if (resp.StatusCode == HttpStatusCode.TooManyRequests || (rpcMessage is not null && rpcMessage.Contains("تجاوزت الحد اليومي", StringComparison.Ordinal)))
                {
                    throw new CloudAiException(CloudAiErrorCode.QuotaExceeded, string.IsNullOrWhiteSpace(rpcMessage) ? "تم الوصول للحد اليومي لاستخدام الترميم السحابي" : rpcMessage);
                }

                if (resp.StatusCode == HttpStatusCode.Unauthorized)
                {
                    throw new CloudAiException(CloudAiErrorCode.Unauthorized, "انتهت صلاحية الجلسة أو التوكن غير صالح — يرجى إعادة تسجيل الدخول");
                }

                return null;
            }

            using JsonDocument doc = JsonDocument.Parse(rawBody);
            JsonElement root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object &&
                root.TryGetProperty("used_today", out JsonElement usedEl) &&
                root.TryGetProperty("daily_limit", out JsonElement limitEl) &&
                usedEl.TryGetInt32(out int usedToday) &&
                limitEl.TryGetInt32(out int dailyLimit) &&
                dailyLimit > 0 && usedToday >= 0)
            {
                return new CloudAiQuotaSnapshot(usedToday, dailyLimit, DateTimeOffset.UtcNow, session.UserIdentifier);
            }
        }
        catch (CloudAiException) { throw; }
        catch (OperationCanceledException) when (budgetCt.IsCancellationRequested) { throw; }
        catch { }

        return null;
    }

    private static CloudAiQuotaSnapshot? ResolveServerQuotaSnapshot(
        int? responseUsedToday,
        int? responseDailyLimit,
        CloudAiQuotaSnapshot? precheckQuota,
        string userIdentifier)
    {
        if (responseUsedToday is int used && used >= 0 && responseDailyLimit is int limit && limit > 0)
        {
            return new CloudAiQuotaSnapshot(used, limit, DateTimeOffset.UtcNow, userIdentifier);
        }

        if (precheckQuota is not null && precheckQuota.DailyLimit > 0 && precheckQuota.UsedToday >= 0)
        {
            return new CloudAiQuotaSnapshot(precheckQuota.UsedToday + 1, precheckQuota.DailyLimit, DateTimeOffset.UtcNow, userIdentifier);
        }

        return null;
    }

    public void Dispose()
    {
        if (_disposed) { return; }
        _disposed = true;
        if (_ownsHttpClient) { _httpClient.Dispose(); }
    }
}
