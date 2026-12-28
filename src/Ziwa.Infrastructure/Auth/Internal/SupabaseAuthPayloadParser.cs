using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Auth;

namespace Ziwa.Infrastructure.Auth;

public sealed partial class SupabaseAuthClient
{
    private static ParsedAuthResponse ParseAuthResponse(byte[] jsonBytes)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonBytes);
            JsonElement root = doc.RootElement;
            string accessToken = GetJsonString(root, "access_token") ?? string.Empty;
            string refreshToken = GetJsonString(root, "refresh_token") ?? string.Empty;
            string userId = GetJsonString(root, "id") ?? string.Empty;
            string email = string.Empty;
            string displayName = string.Empty;

            if (root.TryGetProperty("user", out JsonElement userEl) && userEl.ValueKind == JsonValueKind.Object)
            {
                userId = GetJsonString(userEl, "id") ?? userId;
                email = GetJsonString(userEl, "email") ?? string.Empty;
                if (userEl.TryGetProperty("user_metadata", out JsonElement meta) && meta.ValueKind == JsonValueKind.Object)
                {
                    displayName = GetJsonString(meta, "name") ?? GetJsonString(meta, "full_name") ?? string.Empty;
                }
            }

            return new ParsedAuthResponse(userId, email, displayName, accessToken, refreshToken);
        }
        catch
        {
            return new ParsedAuthResponse(string.Empty, string.Empty, string.Empty, string.Empty, string.Empty);
        }
    }

    private static SupabaseProfileDto ParseProfileDto(JsonElement obj)
    {
        string plan = GetJsonString(obj, "plan") ?? "free";
        string status = GetJsonString(obj, "status") ?? "none";
        string? licenseKey = GetJsonString(obj, "license_key");
        DateTimeOffset? expiresAt = null;
        string? rawExp = GetJsonString(obj, "expires_at");
        if (!string.IsNullOrWhiteSpace(rawExp) && DateTimeOffset.TryParse(rawExp, out DateTimeOffset parsedExp))
        {
            expiresAt = parsedExp;
        }

        return new SupabaseProfileDto(plan, status, expiresAt, licenseKey);
    }

    private static AuthException MapRawAuthHttpFailure(HttpStatusCode statusCode, byte[] respBytes, string fallbackArabic)
    {
        string? raw = TryExtractErrorMessage(respBytes);
        if (string.IsNullOrWhiteSpace(raw))
        {
            return new AuthException(
                statusCode == HttpStatusCode.TooManyRequests ? AuthErrorCode.RateLimited : AuthErrorCode.ServerError,
                fallbackArabic);
        }

        (AuthErrorCode code, string mappedAr) = SupabaseAuthErrorMapper.MapRawError(raw);
        return new AuthException(code, string.IsNullOrWhiteSpace(mappedAr) ? fallbackArabic : mappedAr);
    }

    private static string? TryExtractErrorMessage(byte[] jsonBytes)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(jsonBytes);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            return GetJsonString(root, "msg")
                ?? GetJsonString(root, "message")
                ?? GetJsonString(root, "error_description")
                ?? GetJsonString(root, "error");
        }
        catch
        {
            return null;
        }
    }

    private static string? GetJsonString(JsonElement obj, string propName) =>
        obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(propName, out JsonElement val) &&
        val.ValueKind == JsonValueKind.String
            ? val.GetString()
            : null;

    private static string ResolveDisplayName(string primary, string fallback, string email)
    {
        if (!string.IsNullOrWhiteSpace(primary)) { return primary.Trim(); }
        if (!string.IsNullOrWhiteSpace(fallback)) { return fallback.Trim(); }
        return email;
    }

    private static string ComputeDeviceHash()
    {
        string raw = $"{Environment.MachineName}:{Environment.UserName}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(raw));
        return Convert.ToHexStringLower(hash.AsSpan(0, 12));
    }
}
