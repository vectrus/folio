using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace Folio.App.Ingest;

/// <summary>
/// Fetches pages from the public internet only. The address is checked at the moment of connecting,
/// so a name or a redirect that leads to this computer or the local network is refused as well.
/// </summary>
public static class PublicNetworkHandler
{
    public const string Refusal = "Refusing to fetch a local/internal network address.";

    public static SocketsHttpHandler Create() => new()
    {
        MaxAutomaticRedirections = 8,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = ConnectAsync,
    };

    private static async ValueTask<Stream> ConnectAsync(
        SocketsHttpConnectionContext context,
        CancellationToken cancellationToken)
    {
        string target = context.InitialRequestMessage.RequestUri?.IdnHost.Trim('[', ']') ?? context.DnsEndPoint.Host;
        bool viaProxy = !string.Equals(target, context.DnsEndPoint.Host.Trim('[', ']'), StringComparison.OrdinalIgnoreCase);
        IPAddress[] addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancellationToken);
        if (viaProxy)
        {
            // A company proxy often sits on the local network. Then the page's own name is what counts.
            await EnsurePublicAsync(target, cancellationToken);
        }
        else if (addresses.Length == 0 || addresses.Any(IsLocalOrPrivate))
        {
            throw new BlockedAddressException();
        }

        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            // Connect to the addresses that were checked, not to the name: a second lookup could differ.
            await socket.ConnectAsync(addresses, context.DnsEndPoint.Port, cancellationToken);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    private static async Task EnsurePublicAsync(string host, CancellationToken cancellationToken)
    {
        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(host, cancellationToken);
        }
        catch (SocketException)
        {
            // Behind some proxies only the proxy can look up names.
            return;
        }

        if (addresses.Any(IsLocalOrPrivate))
        {
            throw new BlockedAddressException();
        }
    }

    public static bool IsLocalOrPrivate(string host)
    {
        string name = host.Trim('[', ']').TrimEnd('.');
        return IPAddress.TryParse(name, out IPAddress? ip)
            ? IsLocalOrPrivate(ip)
            : name.Equals("localhost", StringComparison.OrdinalIgnoreCase) ||
              name.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) ||
              name.EndsWith(".local", StringComparison.OrdinalIgnoreCase) ||
              name.EndsWith(".internal", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsLocalOrPrivate(IPAddress address)
    {
        IPAddress ip = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        if (IPAddress.IsLoopback(ip) || ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any))
        {
            return true;
        }

        byte[] b = ip.GetAddressBytes();
        if (ip.AddressFamily == AddressFamily.InterNetwork)
        {
            return b[0] is 0 or 10 or 127 or >= 224 ||
                   (b[0] == 172 && b[1] is >= 16 and <= 31) ||
                   (b[0] == 192 && b[1] == 168) ||
                   (b[0] == 169 && b[1] == 254) ||
                   (b[0] == 100 && b[1] is >= 64 and <= 127);
        }

        return ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || (b[0] & 0xFE) == 0xFC;
    }

    public sealed class BlockedAddressException() : IOException(Refusal);
}
