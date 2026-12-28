using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using SkiaSharp;
using Ziwa.Infrastructure.Assets;

namespace Ziwa.Infrastructure.Bridge;

public sealed partial class KestrelPhoneBridgeService
{
    private static async Task<(bool WithinLimit, byte[]? Bytes)> ReadBoundedBytesAsync(
        Stream stream,
        long maxBytes,
        CancellationToken ct)
    {
        using var ms = new MemoryStream();
        byte[] buffer = new byte[64 * 1024];
        long total = 0;
        while (true)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(), ct).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                return (false, null);
            }

            ms.Write(buffer, 0, read);
        }

        return (true, ms.ToArray());
    }

    private static bool IsSupportedImageMagicBytes(ReadOnlySpan<byte> header)
    {
        if (FileImageAssetImporter.HasSupportedRasterMagicBytes(header))
        {
            return true;
        }

        return header.Length >= 6 &&
               header[0] == (byte)'G' && header[1] == (byte)'I' && header[2] == (byte)'F' &&
               header[3] == (byte)'8' && (header[4] == (byte)'7' || header[4] == (byte)'9') &&
               header[5] == (byte)'a';
    }

    private static bool TryDecodeImageBounds(byte[] bytes, out int widthPx, out int heightPx)
    {
        try
        {
            using var data = SKData.CreateCopy(bytes);
            using var codec = SKCodec.Create(data);
            if (codec is not null &&
                codec.Info.Width > 0 &&
                codec.Info.Height > 0 &&
                codec.Info.Width <= Ziwa.Rendering.Assets.AssetStore.MaxImageEdgePx &&
                codec.Info.Height <= Ziwa.Rendering.Assets.AssetStore.MaxImageEdgePx &&
                (long)codec.Info.Width * codec.Info.Height <= Ziwa.Rendering.Assets.AssetStore.MaxImagePixels)
            {
                widthPx = codec.Info.Width;
                heightPx = codec.Info.Height;
                return true;
            }
        }
        catch
        {
        }

        widthPx = 0;
        heightPx = 0;
        return false;
    }

    internal static string DiscoverLocalIpv4()
    {
        try
        {
            using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
            socket.Connect("8.8.8.8", 80);
            if (socket.LocalEndPoint is IPEndPoint { Address: { } routedIp } &&
                routedIp.AddressFamily == AddressFamily.InterNetwork &&
                !IPAddress.IsLoopback(routedIp))
            {
                return routedIp.ToString();
            }
        }
        catch
        {
        }

        string? preferredIp = null;
        string? fallbackIp = null;
        try
        {
            foreach (NetworkInterface nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up ||
                    nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                {
                    continue;
                }

                string lower = nic.Name.ToLowerInvariant();
                bool isVirtual =
                    lower.Contains("vethernet", StringComparison.Ordinal) ||
                    lower.Contains("wsl", StringComparison.Ordinal) ||
                    lower.Contains("docker", StringComparison.Ordinal) ||
                    lower.Contains("virtual", StringComparison.Ordinal) ||
                    lower.Contains("vbox", StringComparison.Ordinal) ||
                    lower.Contains("vmnet", StringComparison.Ordinal) ||
                    lower.Contains("tailscale", StringComparison.Ordinal) ||
                    lower.Contains("zerotier", StringComparison.Ordinal) ||
                    lower.Contains("tap", StringComparison.Ordinal) ||
                    lower.Contains("tun", StringComparison.Ordinal);

                foreach (UnicastIPAddressInformation unicast in nic.GetIPProperties().UnicastAddresses)
                {
                    IPAddress ip = unicast.Address;
                    if (ip.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(ip))
                    {
                        continue;
                    }

                    byte[] octets = ip.GetAddressBytes();
                    bool isLanRange = (octets[0] == 192 && octets[1] == 168) || octets[0] == 10;
                    string ipStr = ip.ToString();
                    if (!isVirtual && isLanRange)
                    {
                        return ipStr;
                    }

                    if (!isVirtual && preferredIp is null)
                    {
                        preferredIp = ipStr;
                    }
                    else if (fallbackIp is null)
                    {
                        fallbackIp = ipStr;
                    }
                }
            }
        }
        catch
        {
        }

        return preferredIp ?? fallbackIp ?? "127.0.0.1";
    }

    private static async Task<WebSocket> ConnectDefaultWebSocketAsync(Uri uri, CancellationToken ct)
    {
        var client = new ClientWebSocket();
        await client.ConnectAsync(uri, ct).ConfigureAwait(false);
        return client;
    }

    private static async ValueTask SendWebSocketTextAsync(WebSocket socket, SemaphoreSlim sendLock, string json, CancellationToken ct)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(json);
        await sendLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (socket.State == WebSocketState.Open)
            {
                await socket.SendAsync(bytes.AsMemory(), WebSocketMessageType.Text, endOfMessage: true, ct).ConfigureAwait(false);
            }
        }
        finally
        {
            sendLock.Release();
        }
    }

    private static byte[] LoadEmbeddedCameraPageHtml()
    {
        Assembly asm = typeof(KestrelPhoneBridgeService).Assembly;
        const string resourceName = "Ziwa.Infrastructure.Bridge.Embedded.PhoneCameraPage.html";
        using Stream? stream = asm.GetManifestResourceStream(resourceName)
            ?? throw new InvalidOperationException($"Missing embedded resource '{resourceName}'.");
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        return ms.ToArray();
    }
}
