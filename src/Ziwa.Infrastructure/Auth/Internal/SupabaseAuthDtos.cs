using Ziwa.Application.Abstractions;

namespace Ziwa.Infrastructure.Auth;

public sealed partial class SupabaseAuthClient
{
    private enum ProfileFetchOutcome
    {
        Succeeded,
        Unauthorized,
        TransientError,
    }

    private enum RefreshStatus
    {
        Succeeded,
        AdoptedConcurrentRotation,
        InvalidOrRevoked,
        TransientError,
    }

    private enum SessionCheckOutcome
    {
        ActiveOrNetworkUnknown,
        Superseded,
    }

    private sealed record RefreshOutcome(RefreshStatus Status, PersistedAuthSession? UpdatedSession);
    private sealed record ParsedAuthResponse(string UserId, string Email, string DisplayName, string AccessToken, string RefreshToken);
    private sealed record ParsedAuthUserInfo(string UserId, string Email, string FullName);
    private sealed record SupabaseProfileDto(string Plan, string Status, DateTimeOffset? ExpiresAtUtc, string? LicenseKey);
}
