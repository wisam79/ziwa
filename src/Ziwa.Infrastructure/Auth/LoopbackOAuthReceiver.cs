using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Ziwa.Application.Abstractions;
using Ziwa.Domain.Auth;

namespace Ziwa.Infrastructure.Auth;

public sealed record OAuthCodeResult(string AuthorizationCode);

public sealed class LoopbackOAuthReceiver : IAsyncDisposable
{
    private const int MaxExchangeBodyBytes = 64 * 1024;
    private static readonly string[] AllowedExchangeMethods = ["POST", "OPTIONS", "GET", "PUT", "DELETE", "HEAD", "PATCH"];

    private readonly WebApplication _app;
    private readonly TaskCompletionSource<OAuthCodeResult> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly HashSet<string> _allowedOrigins;
    private readonly string _codeVerifier;
    private int _exchangedFlag;
    private bool _disposed;

    public LoopbackOAuthReceiver()
    {
        byte[] verifierBytes = RandomNumberGenerator.GetBytes(32);
        _codeVerifier = Base64Url.EncodeToString(verifierBytes);
        CodeChallenge = Base64Url.EncodeToString(SHA256.HashData(Encoding.ASCII.GetBytes(_codeVerifier)));

        _allowedOrigins = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.Logging.ClearProviders();
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = MaxExchangeBodyBytes;
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);
            kestrel.Listen(IPAddress.Loopback, 0);
        });
        builder.Services.Configure<FormOptions>(form =>
        {
            form.ValueLengthLimit = MaxExchangeBodyBytes;
            form.MultipartBodyLengthLimit = MaxExchangeBodyBytes;
        });

        _app = builder.Build();
        _app.MapGet("/callback", static (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-store";
            return Results.Content(BuildCallbackHtml(), "text/html; charset=utf-8");
        });
        _app.MapMethods("/exchange", AllowedExchangeMethods, (Delegate)HandleExchangeAsync);

        Task.Run(() => _app.StartAsync()).GetAwaiter().GetResult();

        IServerAddressesFeature? addrFeature = _app.Services
            .GetRequiredService<IServer>()
            .Features
            .Get<IServerAddressesFeature>();
        string? boundAddress = addrFeature?.Addresses.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(boundAddress) || !Uri.TryCreate(boundAddress, UriKind.Absolute, out Uri? boundUri))
        {
            Task.Run(() => _app.DisposeAsync().AsTask()).GetAwaiter().GetResult();
            throw new InvalidOperationException("تعذر بدء مستقبل المصادقة المحلي.");
        }

        Port = boundUri.Port;
        CallbackUri = new Uri($"http://127.0.0.1:{Port}/callback", UriKind.Absolute);
        _allowedOrigins.Add($"http://127.0.0.1:{Port}");
        _allowedOrigins.Add($"http://localhost:{Port}");
    }

    public int Port { get; }
    public Uri CallbackUri { get; }
    public string CodeChallenge { get; }
    public string CodeVerifier => _codeVerifier;

    public static Uri BuildSupabaseGoogleAuthorizeUri(Uri supabaseBaseUri, Uri callbackUri, string codeChallenge)
    {
        ArgumentNullException.ThrowIfNull(supabaseBaseUri);
        ArgumentNullException.ThrowIfNull(callbackUri);
        if (string.IsNullOrWhiteSpace(codeChallenge))
        {
            throw new ArgumentException("PKCE code challenge is required.", nameof(codeChallenge));
        }

        // GoTrue treats a custom state parameter as an internal flow_state UUID, so bind the flow
        // with PKCE instead. The verifier never leaves this process.
        string encodedRedirect = Uri.EscapeDataString(callbackUri.AbsoluteUri);
        string encodedChallenge = Uri.EscapeDataString(codeChallenge);
        return new Uri(supabaseBaseUri, $"/auth/v1/authorize?provider=google&redirect_to={encodedRedirect}&code_challenge={encodedChallenge}&code_challenge_method=s256");
    }

    public async Task<OAuthCodeResult> WaitForCodeAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var timeoutCts = new CancellationTokenSource(timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeoutCts.Token);
        using var reg = linked.Token.Register(() =>
        {
            if (cancellationToken.IsCancellationRequested)
            {
                _tcs.TrySetCanceled(cancellationToken);
            }
            else
            {
                _tcs.TrySetException(new AuthException(
                    AuthErrorCode.OAuthTimeout,
                    "انتهى وقت تسجيل الدخول (2 دقيقة). يرجى المحاولة مرة أخرى"));
            }
        });

        return await _tcs.Task.ConfigureAwait(false);
    }

    private async Task<IResult> HandleExchangeAsync(HttpContext context)
    {
        string origin = context.Request.Headers.Origin.ToString();
        if (string.IsNullOrWhiteSpace(origin) || !_allowedOrigins.Contains(origin))
        {
            return Results.Text("Forbidden Origin", "text/plain; charset=utf-8", statusCode: StatusCodes.Status403Forbidden);
        }

        context.Response.Headers.AccessControlAllowOrigin = origin;
        context.Response.Headers.AccessControlAllowMethods = "POST, OPTIONS";
        context.Response.Headers.AccessControlAllowHeaders = "Content-Type";

        if (HttpMethods.IsOptions(context.Request.Method))
        {
            return Results.Ok();
        }

        if (!HttpMethods.IsPost(context.Request.Method))
        {
            return Results.Text("Method Not Allowed", "text/plain; charset=utf-8", statusCode: StatusCodes.Status405MethodNotAllowed);
        }

        IFormCollection form;
        try
        {
            form = await context.Request.ReadFormAsync(context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is InvalidOperationException or BadHttpRequestException or InvalidDataException)
        {
            return Results.Text("Invalid form payload", "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
        }

        string code = form["code"].ToString().Trim();
        if (code.Length is 0 or > 2048 || code.Any(char.IsControl))
        {
            return Results.Text("Missing authorization code", "text/plain; charset=utf-8", statusCode: StatusCodes.Status400BadRequest);
        }

        if (Interlocked.CompareExchange(ref _exchangedFlag, 1, 0) != 0)
        {
            return Results.Text("Already exchanged", "text/plain; charset=utf-8", statusCode: StatusCodes.Status409Conflict);
        }

        _tcs.TrySetResult(new OAuthCodeResult(code));
        return Results.Text("OK", "text/plain; charset=utf-8", statusCode: StatusCodes.Status200OK);
    }

    private static string BuildCallbackHtml() =>
        """
        <!DOCTYPE html>
        <html lang="ar" dir="rtl">
        <head>
            <meta charset="UTF-8">
            <title>جاري تسجيل الدخول...</title>
        </head>
        <body style="font-family: system-ui, sans-serif; text-align: center; margin-top: 50px; background-color: #0f172a; color: #f8fafc;">
            <div style="margin: auto; background-color: #1e293b; border: 1px solid #334155; padding: 30px; border-radius: 16px; max-width: 420px;">
                <h2 id="msg">جاري مصادقة الحساب، يرجى الانتظار...</h2>
                <p style="color: #94a3b8;">يمكنك العودة إلى تطبيق Ziwa Studio بعد نجاح المصادقة.</p>
            </div>
            <script>
                const params = new URLSearchParams(window.location.search);
                const err = params.get('error_description') || params.get('error');
                const code = params.get('code');
                const setMsg = (t) => { document.getElementById('msg').innerText = t; };
                if (code) {
                    fetch('/exchange', { method: 'POST', headers: { 'Content-Type': 'application/x-www-form-urlencoded' }, body: 'code=' + encodeURIComponent(code) })
                        .then(r => setMsg(r.ok ? 'تم تسجيل الدخول بنجاح! يمكنك إغلاق هذه الصفحة والعودة إلى Ziwa Studio.' : 'فشلت المصادقة (' + r.status + ')'))
                        .catch(() => setMsg('تعذر الاتصال بالتطبيق المحلي. أعد المحاولة من التطبيق.'));
                } else if (err) {
                    setMsg('فشلت المصادقة: ' + decodeURIComponent(err.replace(/\+/g, ' ')));
                } else {
                    setMsg('الرابط غير صحيح أو منتهي الصلاحية.');
                }
            </script>
        </body>
        </html>
        """;

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            await _app.StopAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch
        {
        }

        await _app.DisposeAsync().ConfigureAwait(false);
    }
}
