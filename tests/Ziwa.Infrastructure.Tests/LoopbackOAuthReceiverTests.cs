using System.Net;
using Xunit;
using Ziwa.Infrastructure.Auth;

namespace Ziwa.Infrastructure.Tests;

public sealed class LoopbackOAuthReceiverTests
{
    [Fact]
    public async Task KestrelOAuthReceiver_EnforcesOriginMethodReplayAndResolvesCode()
    {
        await using var receiver = new LoopbackOAuthReceiver();

        Assert.True(receiver.Port > 0);
        Assert.DoesNotContain('+', receiver.CodeVerifier);
        Assert.DoesNotContain('/', receiver.CodeVerifier);
        Assert.DoesNotContain('=', receiver.CodeVerifier);
        Assert.DoesNotContain('+', receiver.CodeChallenge);
        Assert.DoesNotContain('/', receiver.CodeChallenge);
        Assert.DoesNotContain('=', receiver.CodeChallenge);

        using var client = new HttpClient();
        string baseUrl = $"http://127.0.0.1:{receiver.Port}";

        // GET /callback serves HTML
        using HttpResponseMessage cbResp = await client.GetAsync($"{baseUrl}/callback");
        Assert.Equal(HttpStatusCode.OK, cbResp.StatusCode);
        Assert.Equal("text/html", cbResp.Content.Headers.ContentType?.MediaType);

        // Missing Origin is rejected with 403
        using HttpResponseMessage noOriginResp = await client.PostAsync(
            $"{baseUrl}/exchange",
            new FormUrlEncodedContent([new("code", "abc123")]));
        Assert.Equal(HttpStatusCode.Forbidden, noOriginResp.StatusCode);

        // Wrong Origin is rejected with 403
        using var badOriginReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/exchange")
        {
            Content = new FormUrlEncodedContent([new("code", "abc123")]),
        };
        badOriginReq.Headers.Add("Origin", "https://evil.example");
        using HttpResponseMessage badOriginResp = await client.SendAsync(badOriginReq);
        Assert.Equal(HttpStatusCode.Forbidden, badOriginResp.StatusCode);

        // OPTIONS preflight with valid Origin returns 200
        using var optionsReq = new HttpRequestMessage(HttpMethod.Options, $"{baseUrl}/exchange");
        optionsReq.Headers.Add("Origin", baseUrl);
        using HttpResponseMessage optionsResp = await client.SendAsync(optionsReq);
        Assert.Equal(HttpStatusCode.OK, optionsResp.StatusCode);

        // GET /exchange with valid Origin returns 405
        using var getExchangeReq = new HttpRequestMessage(HttpMethod.Get, $"{baseUrl}/exchange");
        getExchangeReq.Headers.Add("Origin", baseUrl);
        using HttpResponseMessage getExchangeResp = await client.SendAsync(getExchangeReq);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, getExchangeResp.StatusCode);

        // Valid POST /exchange resolves authorization code
        using var validReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/exchange")
        {
            Content = new FormUrlEncodedContent([new("code", "test-oauth-code-42")]),
        };
        validReq.Headers.Add("Origin", baseUrl);
        using HttpResponseMessage validResp = await client.SendAsync(validReq);
        Assert.Equal(HttpStatusCode.OK, validResp.StatusCode);

        OAuthCodeResult result = await receiver.WaitForCodeAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        Assert.Equal("test-oauth-code-42", result.AuthorizationCode);

        // Replay is rejected with 409 Conflict
        using var replayReq = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/exchange")
        {
            Content = new FormUrlEncodedContent([new("code", "second-code")]),
        };
        replayReq.Headers.Add("Origin", baseUrl);
        using HttpResponseMessage replayResp = await client.SendAsync(replayReq);
        Assert.Equal(HttpStatusCode.Conflict, replayResp.StatusCode);
    }
}
