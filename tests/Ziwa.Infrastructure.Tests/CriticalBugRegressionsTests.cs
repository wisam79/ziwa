using System.Net;
using System.Text;
using SkiaSharp;
using Xunit;
using Ziwa.Application.Abstractions;
using Ziwa.Application.Persistence;
using Ziwa.Domain.Auth;
using Ziwa.Domain.Scanner;
using Ziwa.Infrastructure.Ai;
using Ziwa.Infrastructure.Auth;
using Ziwa.Infrastructure.IO;
using Ziwa.Infrastructure.Scanner;
using Ziwa.Rendering.Assets;

namespace Ziwa.Infrastructure.Tests;

public sealed class CriticalBugRegressionsTests
{
    [Fact]
    public async Task AtomicLocalAuthSessionStore_RecoversFromCorruptMasterKeyOnSave()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-corrupt-key-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            string authDir = Path.Combine(tempRoot, "Auth");
            Directory.CreateDirectory(authDir);
            await File.WriteAllBytesAsync(Path.Combine(authDir, "storage.key"), [0xDE, 0xAD, 0xBE, 0xEF]);

            var store = new AtomicLocalAuthSessionStore(new ProjectStorageOptions(tempRoot), new AtomicFileWriter());
            Assert.Null(await store.LoadAsync());

            var profile = new UserAccountProfile("u-1", "u@ziwa.app", "User", "free", "none", null, null, DateTimeOffset.UtcNow);
            await store.SaveAsync(new PersistedAuthSession(profile, "tok-1", "ref-1", null));

            PersistedAuthSession? reloaded = await store.LoadAsync();
            Assert.NotNull(reloaded);
            Assert.Equal("tok-1", reloaded!.AccessToken);
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    [Fact]
    public async Task SupabaseAuthClient_LogoutDuringInitializeAsync_DoesNotResurrectSession()
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "ziwa-init-logout-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempRoot);
        try
        {
            var localStore = new AtomicLocalAuthSessionStore(new ProjectStorageOptions(tempRoot), new AtomicFileWriter());
            var cloudStore = new CloudAuthSessionStore();
            var profile = new UserAccountProfile("u-2", "u2@ziwa.app", "U2", "pro", "active", DateTimeOffset.UtcNow.AddDays(30), "K", DateTimeOffset.UtcNow);
            await localStore.SaveAsync(new PersistedAuthSession(profile, "jwt-2", "ref-2", "sess-2"));

            var handler = new SlowJsonHandler();
            var options = new SupabaseAuthOptions
            {
                SupabaseUrl = SupabaseAuthOptions.DefaultSupabaseUrl,
                SupabasePublishableKey = "sb_publishable_test_key",
                CustomHttpHandler = handler,
            };

            using var client = new SupabaseAuthClient(options, localStore, cloudStore);
            Task<UserAccountProfile> initTask = client.InitializeAsync();
            await handler.Entered.Task;
            await client.LogoutAsync();
            handler.Release.TrySetResult();

            try { await initTask; } catch (AuthException) { } catch (OperationCanceledException) { }

            Assert.False(client.IsAuthenticated);
            Assert.Null(cloudStore.GetCurrentSession());
            Assert.Null(await localStore.LoadAsync());
        }
        finally
        {
            if (Directory.Exists(tempRoot)) { Directory.Delete(tempRoot, recursive: true); }
        }
    }

    [Fact]
    public async Task OpenCvDocumentScanner_DetectsOnSub32PxImageWithoutStrideCorruption()
    {
        using var assetStore = new AssetStore();
        using var bmp = new SKBitmap(24, 24, SKColorType.Rgba8888, SKAlphaType.Unpremul);
        bmp.Erase(SKColors.White);
        using SKData encoded = bmp.Encode(SKEncodedImageFormat.Png, 100);
        var assetId = assetStore.RegisterAsset(encoded.ToArray());

        using var scanner = new OpenCvDocumentScanner(assetStore, new DocumentScannerOptions { EnableNeuralDetector = false });
        ScanDetectionResult result = await scanner.DetectDocumentsAsync(assetId, ScanDetectionMode.AutoSingleOrMulti);
        Assert.Equal(24, result.ImageWidthPx);
        Assert.Equal(24, result.ImageHeightPx);
        Assert.NotEmpty(result.Regions);
    }

    private sealed class SlowJsonHandler : HttpMessageHandler
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri?.PathAndQuery ?? string.Empty;
            if (path.StartsWith("/rest/v1/profiles", StringComparison.Ordinal))
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
                return new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""[{"plan":"pro","status":"active","expires_at":"2027-01-01T00:00:00Z"}]""", Encoding.UTF8, "application/json"),
                };
            }

            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("""{"success":true}""", Encoding.UTF8, "application/json"),
            };
        }
    }
}
