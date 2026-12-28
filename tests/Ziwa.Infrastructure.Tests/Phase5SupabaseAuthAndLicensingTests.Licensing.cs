using System.Net;
using System.Text;
using Xunit;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Auth;
using Ziwa.Infrastructure.Ai;
using Ziwa.Infrastructure.Auth;
using Ziwa.Infrastructure.IO;

namespace Ziwa.Infrastructure.Tests;

public sealed partial class Phase5SupabaseAuthAndLicensingTests
{
    [Fact]
    public async Task GoogleOAuthLoopback_EnforcesOriginStateAndSingleExchangeGuards()
    {
        string tempRoot = CreateTempDir("ziwa-p501-oauth-");
        try
        {
            var localStore = new AtomicLocalAuthSessionStore(new ProjectStorageOptions(tempRoot), new AtomicFileWriter());
            var cloudStore = new CloudAuthSessionStore();

            // Keep the login in flight until the test has checked the receiver's response.
            var userResponse = new TaskCompletionSource<HttpResponseMessage>(TaskCreationOptions.RunContinuationsAsynchronously);
            var tokenRequestBodies = new List<string>();
            using var handler = new DelegateHttpHandler((req, _, ct) =>
            {
                string path = req.RequestUri!.PathAndQuery;
                if (path.StartsWith("/auth/v1/token?grant_type=pkce", StringComparison.Ordinal))
                {
                    tokenRequestBodies.Add(req.Content?.ReadAsStringAsync(ct).GetAwaiter().GetResult() ?? string.Empty);
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"access_token":"oauth-jwt-ok","refresh_token":"oauth-ref-ok"}"""));
                }

                if (path.StartsWith("/auth/v1/user", StringComparison.Ordinal))
                {
                    return userResponse.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
                }

                if (path.StartsWith("/rest/v1/profiles", StringComparison.Ordinal))
                {
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, """[{"plan":"enterprise","status":"active","expires_at":"2027-12-31T00:00:00Z"}]"""));
                }

                if (path.StartsWith("/rest/v1/rpc/claim_session", StringComparison.Ordinal))
                {
                    return Task.FromResult(JsonResp(HttpStatusCode.OK, """{"success":true}"""));
                }

                return Task.FromResult(JsonResp(HttpStatusCode.NotFound, "{}"));
            });

            Uri? capturedAuthUri = null;
            var launcherReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var browser = new DelegateBrowserLauncher(uri =>
            {
                capturedAuthUri = uri;
                launcherReady.TrySetResult();
            });

            var options = new SupabaseAuthOptions
            {
                SupabaseUrl = SupabaseAuthOptions.DefaultSupabaseUrl,
                SupabasePublishableKey = "sb_publishable_test_key",
                CustomHttpHandler = handler,
            };

            using var client = new SupabaseAuthClient(options, localStore, cloudStore, browser);
            Task<UserAccountProfile> oauthTask = client.LoginWithGoogleAsync();
            await launcherReady.Task;

            Assert.NotNull(capturedAuthUri);
            Assert.DoesNotContain("&state=", capturedAuthUri!.Query, StringComparison.OrdinalIgnoreCase);
            var authQuery = System.Web.HttpUtility.ParseQueryString(capturedAuthUri.Query);
            Assert.Equal("s256", authQuery["code_challenge_method"]);
            Assert.False(string.IsNullOrWhiteSpace(authQuery["code_challenge"]));

            // Extract loopback callback URL from redirect_to
            string redirectParam = authQuery["redirect_to"]!;
            var callbackUri = new Uri(redirectParam);
            string baseLoopback = $"{callbackUri.Scheme}://{callbackUri.Authority}";

            using var http = new HttpClient();
            string callbackHtml = await http.GetStringAsync(callbackUri);
            Assert.DoesNotContain("state=", callbackHtml, StringComparison.OrdinalIgnoreCase);

            // Untrusted Origin -> 403 Forbidden
            using (var badOriginReq = new HttpRequestMessage(HttpMethod.Post, $"{baseLoopback}/exchange"))
            {
                badOriginReq.Headers.TryAddWithoutValidation("Origin", "https://evil.example");
                badOriginReq.Content = new StringContent("code=auth-code-1", Encoding.UTF8, "application/x-www-form-urlencoded");
                using HttpResponseMessage resp = await http.SendAsync(badOriginReq);
                Assert.Equal(HttpStatusCode.Forbidden, resp.StatusCode);
            }

            // Missing authorization code -> 400 Bad Request (raw tokens are no longer accepted)
            using (var missingCodeReq = new HttpRequestMessage(HttpMethod.Post, $"{baseLoopback}/exchange"))
            {
                missingCodeReq.Headers.TryAddWithoutValidation("Origin", baseLoopback);
                missingCodeReq.Content = new StringContent("access_token=forged", Encoding.UTF8, "application/x-www-form-urlencoded");
                using HttpResponseMessage resp = await http.SendAsync(missingCodeReq);
                Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
            }

            // Valid first exchange -> 200 OK
            using (var validReq = new HttpRequestMessage(HttpMethod.Post, $"{baseLoopback}/exchange"))
            {
                validReq.Headers.TryAddWithoutValidation("Origin", baseLoopback);
                validReq.Content = new StringContent("code=auth-code-1", Encoding.UTF8, "application/x-www-form-urlencoded");
                using HttpResponseMessage resp = await http.SendAsync(validReq);
                Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
            }

            // Duplicate replay -> 409 Conflict
            using (var replayReq = new HttpRequestMessage(HttpMethod.Post, $"{baseLoopback}/exchange"))
            {
                replayReq.Headers.TryAddWithoutValidation("Origin", baseLoopback);
                replayReq.Content = new StringContent("code=auth-code-2", Encoding.UTF8, "application/x-www-form-urlencoded");
                using HttpResponseMessage resp = await http.SendAsync(replayReq);
                Assert.Equal(HttpStatusCode.Conflict, resp.StatusCode);
            }

            userResponse.SetResult(JsonResp(HttpStatusCode.OK, """{"id":"u-oauth-1","email":"google@ziwa.app","user_metadata":{"full_name":"Google Studio"}}"""));
            UserAccountProfile profile = await oauthTask;
            Assert.Equal("Google Studio", profile.DisplayName);
            Assert.Equal("enterprise", profile.Plan);
            string tokenBody = Assert.Single(tokenRequestBodies);
            Assert.Contains("\"auth_code\":\"auth-code-1\"", tokenBody, StringComparison.Ordinal);
            Assert.Contains("\"code_verifier\":", tokenBody, StringComparison.Ordinal);
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }

    [Fact]
    public async Task AtomicLocalAuthSessionStore_DowngradesTamperedLicenseWithoutValidSignature()
    {
        string tempRoot = CreateTempDir("ziwa-p501-sig-");
        try
        {
            var store = new AtomicLocalAuthSessionStore(new ProjectStorageOptions(tempRoot), new AtomicFileWriter());
            var profile = new UserAccountProfile(
                "u-sig-1",
                "sig@ziwa.app",
                "Sig User",
                "pro",
                "active",
                DateTimeOffset.UtcNow.AddDays(30),
                "ZIWA-KEY",
                DateTimeOffset.UtcNow);
            await store.SaveAsync(new PersistedAuthSession(profile, "jwt-1", "ref-1", "sid-1"));

            string sigPath = Path.Combine(tempRoot, "Auth", "license.sig");
            Assert.True(File.Exists(sigPath));
            await File.WriteAllTextAsync(sigPath, "tampered-signature");

            PersistedAuthSession? loaded = await store.LoadAsync();
            Assert.NotNull(loaded);
            Assert.Equal("free", loaded!.Profile.Plan);
            Assert.Equal("none", loaded.Profile.Status);
        }
        finally
        {
            CleanupTempDir(tempRoot);
        }
    }
}
