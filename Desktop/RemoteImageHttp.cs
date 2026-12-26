using System.Net;
using System.Net.Sockets;

namespace Oonmo;

internal static class RemoteImageHttp
{
    // 로컬·사설·특수 용도 주소로 문서가 임의의 요청을 보내지 않도록 한다.
    private static readonly IPNetwork[] Reserved = new[]
    {
        "0.0.0.0/8", "10.0.0.0/8", "100.64.0.0/10", "127.0.0.0/8", "169.254.0.0/16",
        "172.16.0.0/12", "192.0.0.0/24", "192.0.2.0/24", "192.88.99.0/24", "192.168.0.0/16",
        "198.18.0.0/15", "198.51.100.0/24", "203.0.113.0/24", "224.0.0.0/3",
        "2001::/23", "2001:db8::/32", "2002::/16", "3fff::/20"
    }.Select(IPNetwork.Parse).ToArray();
    private static readonly IPNetwork GlobalV6 = IPNetwork.Parse("2000::/3");

    internal static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (address.AddressFamily == AddressFamily.InterNetworkV6 && !GlobalV6.Contains(address)) return false;
        return !Reserved.Any(range => range.Contains(address));
    }

    internal static bool Allowed(Uri uri)
    {
        if (!uri.IsAbsoluteUri || uri.Scheme is not ("http" or "https") || !uri.IsDefaultPort ||
            uri.UserInfo.Length > 0 || uri.IsLoopback) return false;
        string host = uri.IdnHost.TrimEnd('.');
        if (IPAddress.TryParse(host, out var address)) return PublicAddress(address);
        return uri.HostNameType == UriHostNameType.Dns && host.Contains('.') &&
            !host.EndsWith(".localhost", StringComparison.OrdinalIgnoreCase) &&
            !host.EndsWith(".local", StringComparison.OrdinalIgnoreCase);
    }

    private static async ValueTask<Stream> Connect(SocketsHttpConnectionContext context, CancellationToken token)
    {
        var endpoint = context.DnsEndPoint;
        var addresses = await Dns.GetHostAddressesAsync(endpoint.Host, token);
        if (addresses.Length == 0 || !addresses.All(PublicAddress)) throw new IOException("허용되지 않은 이미지 주소입니다.");
        // 검증한 IP로 직접 연결해 검사와 연결 사이에 DNS 결과가 바뀌지 않도록 한다.
        var socket = new Socket(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
        try
        {
            await socket.ConnectAsync(addresses, endpoint.Port, token);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static HttpMessageHandler CreateHandler() => new SocketsHttpHandler
    {
        UseCookies = false, UseProxy = false, AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectCallback = Connect, PooledConnectionLifetime = TimeSpan.FromMinutes(5)
    };

    internal static async Task<(RemoteImageData Data, TimeSpan Lifetime)> Download(HttpClient client, Uri uri, CancellationToken token)
    {
        var lifetime = TimeSpan.FromMinutes(5);
        for (int hop = 0; hop <= 4 && Allowed(uri); hop++)
        {
            using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
            var cache = response.Headers.CacheControl;
            if (cache is { NoStore: true } or { NoCache: true }) lifetime = TimeSpan.Zero;
            if (cache?.MaxAge is { } age && age < lifetime) lifetime = age;
            if (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Redirect or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                if (response.Headers.Location is not { } location || !Uri.TryCreate(uri, location, out var next) ||
                    uri.Scheme == "https" && next.Scheme != "https") break;
                uri = next;
                continue;
            }
            response.EnsureSuccessStatusCode();
            const int limit = 12 * 1024 * 1024;
            if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException();
            await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
            var bytes = await ImageStore.Read(stream, token, limit).ConfigureAwait(false);
            token.ThrowIfCancellationRequested();
            byte[]? svg = null;
            if (response.Content.Headers.ContentType?.MediaType?.Equals("image/svg+xml", StringComparison.OrdinalIgnoreCase) == true ||
                uri.AbsolutePath.EndsWith(".svg", StringComparison.OrdinalIgnoreCase))
            {
                svg = StaticSvg.Sanitize(bytes);
                bytes = StaticSvg.Render(svg);
            }
            else ImageStore.Validate(bytes);
            return (new RemoteImageData(bytes, svg), lifetime);
        }
        throw new IOException("외부 이미지 주소나 리디렉션을 확인해 주세요.");
    }
}
