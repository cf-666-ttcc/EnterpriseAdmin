using System.Net;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace EnterpriseAdmin.Agents.Mcp;

public static class McpTransportTypes
{
    public const string StreamableHttp = "StreamableHttp";
    public const string Sse = "Sse";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        StreamableHttp,
        Sse
    };

    public static string Normalize(string value) =>
        string.Equals(value.Trim(), Sse, StringComparison.OrdinalIgnoreCase)
            ? Sse
            : StreamableHttp;
}

public static class McpAuthTypes
{
    public const string None = "None";
    public const string Bearer = "Bearer";
    public const string ApiKeyHeader = "ApiKeyHeader";

    public static readonly IReadOnlySet<string> All = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        None,
        Bearer,
        ApiKeyHeader
    };

    public static string Normalize(string value)
    {
        var trimmed = value.Trim();
        if (string.Equals(trimmed, Bearer, StringComparison.OrdinalIgnoreCase))
        {
            return Bearer;
        }

        if (string.Equals(trimmed, ApiKeyHeader, StringComparison.OrdinalIgnoreCase))
        {
            return ApiKeyHeader;
        }

        return None;
    }
}

public static partial class McpEndpointSecurityValidator
{
    private static readonly HashSet<string> ForbiddenHeaderNames =
        new(StringComparer.OrdinalIgnoreCase)
        {
            "Host",
            "Cookie",
            "Set-Cookie",
            "Content-Length",
            "Transfer-Encoding",
            "Connection",
            "Proxy-Authorization",
            "X-Forwarded-For",
            "X-Forwarded-Host"
        };

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{1,47}$", RegexOptions.Compiled)]
    private static partial Regex SlugRegex();

    [GeneratedRegex("^[A-Za-z0-9-]{2,64}$", RegexOptions.Compiled)]
    private static partial Regex HeaderNameRegex();

    public static bool IsValidSlug(string? slug) =>
        !string.IsNullOrWhiteSpace(slug) && SlugRegex().IsMatch(slug.Trim());

    public static bool IsValidAuthHeaderName(string? headerName)
    {
        if (string.IsNullOrWhiteSpace(headerName))
        {
            return false;
        }

        var trimmed = headerName.Trim();
        return HeaderNameRegex().IsMatch(trimmed) && !ForbiddenHeaderNames.Contains(trimmed);
    }

    public static bool TryValidateEndpointFormat(
        string? rawEndpoint,
        bool allowPrivateNetwork,
        out Uri? normalizedUri,
        out string? errorCode)
    {
        normalizedUri = null;
        errorCode = null;

        if (string.IsNullOrWhiteSpace(rawEndpoint))
        {
            errorCode = "AGENT_MCP_ENDPOINT_INVALID";
            return false;
        }

        if (!Uri.TryCreate(rawEndpoint.Trim(), UriKind.Absolute, out var uri))
        {
            errorCode = "AGENT_MCP_ENDPOINT_INVALID";
            return false;
        }

        if (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
        {
            errorCode = "AGENT_MCP_ENDPOINT_INVALID";
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            errorCode = "AGENT_MCP_ENDPOINT_INVALID";
            return false;
        }

        // Non-loopback endpoints MUST use HTTPS.
        if (uri.Scheme == Uri.UriSchemeHttp && !uri.IsLoopback)
        {
            errorCode = "AGENT_MCP_HTTPS_REQUIRED";
            return false;
        }

        if (IPAddress.TryParse(uri.Host, out var ip) && !IsAddressAllowed(ip, allowPrivateNetwork))
        {
            errorCode = "AGENT_MCP_ENDPOINT_BLOCKED";
            return false;
        }

        normalizedUri = uri;
        return true;
    }

    /// <summary>
    /// Performs DNS resolution check at outbound connection time to mitigate DNS rebinding / SSRF to link-local metadata.
    /// </summary>
    public static async Task<(bool Allowed, string? ErrorCode)> ValidateResolvedHostAsync(
        Uri endpoint,
        bool allowPrivateNetwork,
        CancellationToken ct)
    {
        if (IPAddress.TryParse(endpoint.Host, out var literalIp))
        {
            return IsAddressAllowed(literalIp, allowPrivateNetwork)
                ? (true, null)
                : (false, "AGENT_MCP_ENDPOINT_BLOCKED");
        }

        if (endpoint.IsLoopback)
        {
            return (true, null);
        }

        IPAddress[] addresses;
        try
        {
            addresses = await Dns.GetHostAddressesAsync(endpoint.Host, ct).ConfigureAwait(false);
        }
        catch (SocketException)
        {
            return (false, "AGENT_MCP_ENDPOINT_UNREACHABLE");
        }

        if (addresses.Length == 0)
        {
            return (false, "AGENT_MCP_ENDPOINT_UNREACHABLE");
        }

        foreach (var address in addresses)
        {
            if (!IsAddressAllowed(address, allowPrivateNetwork))
            {
                return (false, "AGENT_MCP_ENDPOINT_BLOCKED");
            }
        }

        return (true, null);
    }

    public static bool IsAddressAllowed(IPAddress rawAddress, bool allowPrivateNetwork)
    {
        var address = rawAddress.IsIPv4MappedToIPv6 ? rawAddress.MapToIPv4() : rawAddress;

        // Loopback is explicitly allowed for local development MCP servers.
        if (IPAddress.IsLoopback(address))
        {
            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var bytes = address.GetAddressBytes();

            // Always block 0.0.0.0/8 (unspecified), 169.254.0.0/16 (cloud metadata / link-local), 224.0.0.0/4 (multicast/reserved)
            if (bytes[0] == 0 || (bytes[0] == 169 && bytes[1] == 254) || bytes[0] >= 224)
            {
                return false;
            }

            if (!allowPrivateNetwork)
            {
                // RFC1918 private networks & CGNAT (100.64.0.0/10)
                if (bytes[0] == 10
                    || (bytes[0] == 172 && bytes[1] is >= 16 and <= 31)
                    || (bytes[0] == 192 && bytes[1] == 168)
                    || (bytes[0] == 100 && bytes[1] is >= 64 and <= 127))
                {
                    return false;
                }
            }

            return true;
        }

        if (address.AddressFamily == AddressFamily.InterNetworkV6)
        {
            // Always block unspecified (::), link-local (fe80::/10), multicast (ff00::/8)
            if (address.Equals(IPAddress.IPv6None)
                || address.Equals(IPAddress.IPv6Any)
                || address.IsIPv6LinkLocal
                || address.IsIPv6SiteLocal
                || address.IsIPv6Multicast)
            {
                return false;
            }

            if (!allowPrivateNetwork)
            {
                var bytes = address.GetAddressBytes();
                // Unique Local Addresses fc00::/7
                if ((bytes[0] & 0xFE) == 0xFC)
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    public static string BuildNamespacedToolName(string slug, string rawToolName) =>
        $"mcp_{slug.Trim()}__{rawToolName.Trim()}";

    /// <summary>
    /// Creates an outbound <see cref="SocketsHttpHandler"/> that disables HTTP auto-redirects and enforces
    /// DNS/IP SSRF validation inside <see cref="SocketsHttpHandler.ConnectCallback"/> (preventing TOCTOU DNS rebinding).
    /// </summary>
    public static SocketsHttpHandler CreateSsrfSafeHttpHandler(Func<bool> allowPrivateNetworkResolver)
    {
        ArgumentNullException.ThrowIfNull(allowPrivateNetworkResolver);

        return new SocketsHttpHandler
        {
            UseCookies = false,
            AllowAutoRedirect = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = async (context, ct) =>
            {
                var host = context.DnsEndPoint.Host;
                var port = context.DnsEndPoint.Port;
                var allowPrivate = allowPrivateNetworkResolver();

                IPAddress[] candidates;
                if (IPAddress.TryParse(host, out var literalIp))
                {
                    candidates = [literalIp];
                }
                else
                {
                    candidates = await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);
                    if (candidates.Length == 0)
                    {
                        throw new SocketException((int)SocketError.HostNotFound);
                    }
                }

                foreach (var ip in candidates)
                {
                    if (!IsAddressAllowed(ip, allowPrivate))
                    {
                        throw new HttpRequestException(
                            $"Outbound connection to '{host}' ({ip}) blocked by SSRF security policy (AGENT_ENDPOINT_BLOCKED).");
                    }
                }

                Exception? lastError = null;
                foreach (var ip in candidates)
                {
                    var socket = new Socket(ip.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                    {
                        NoDelay = true
                    };
                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(ip, port), ct).ConfigureAwait(false);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        socket.Dispose();
                        lastError = ex;
                    }
                }

                throw lastError ?? new SocketException((int)SocketError.HostUnreachable);
            }
        };
    }

    public static SocketsHttpHandler CreateSsrfSafeHttpHandler(bool allowPrivateNetwork) =>
        CreateSsrfSafeHttpHandler(() => allowPrivateNetwork);
}
