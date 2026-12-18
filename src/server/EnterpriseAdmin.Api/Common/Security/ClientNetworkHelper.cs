using System.Net;
using System.Net.Sockets;

namespace EnterpriseAdmin.Api.Common.Security;

public static class ClientNetworkHelper
{
    public static string? GetClientIp(HttpContext? httpContext) =>
        NormalizeIp(httpContext?.Connection?.RemoteIpAddress);

    public static string? NormalizeIp(IPAddress? address)
    {
        if (address is null)
        {
            return null;
        }

        var normalized = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        var text = normalized.ToString();
        return text.Length <= 64 ? text : text[..64];
    }

    public static bool TryNormalizeIpAllowlist(string? raw, int maxEntries, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return true;
        }

        var tokens = raw.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (tokens.Length == 0)
        {
            return true;
        }

        if (tokens.Length > maxEntries)
        {
            return false;
        }

        var result = new List<string>(tokens.Length);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var token in tokens)
        {
            if (!TryParseEntry(token, out var canonical, out _))
            {
                return false;
            }

            if (seen.Add(canonical))
            {
                result.Add(canonical);
            }
        }

        normalized = string.Join(",", result);
        return true;
    }

    public static bool IsIpAllowed(string? clientIp, string? allowlistCsv)
    {
        if (string.IsNullOrWhiteSpace(allowlistCsv))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(clientIp) || !IPAddress.TryParse(clientIp.Trim(), out var parsed))
        {
            return false;
        }

        return IsIpAllowed(parsed, allowlistCsv);
    }

    public static bool IsIpAllowed(IPAddress? address, string? allowlistCsv)
    {
        if (string.IsNullOrWhiteSpace(allowlistCsv))
        {
            return true;
        }

        if (address is null)
        {
            return false;
        }

        var normalizedIp = address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;
        var tokens = allowlistCsv.Split([',', ';', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        foreach (var token in tokens)
        {
            if (TryParseEntry(token, out _, out var network) && network.Contains(normalizedIp))
            {
                return true;
            }
        }

        return false;
    }

    private static bool TryParseEntry(string token, out string canonical, out IPNetwork network)
    {
        canonical = string.Empty;
        network = default;
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var slashIndex = token.IndexOf('/');
        if (slashIndex < 0)
        {
            if (!IPAddress.TryParse(token, out var ip))
            {
                return false;
            }

            var normIp = ip.IsIPv4MappedToIPv6 ? ip.MapToIPv4() : ip;
            var hostPrefix = normIp.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
            network = new IPNetwork(normIp, hostPrefix);
            canonical = normIp.ToString();
            return true;
        }

        var ipPart = token[..slashIndex].Trim();
        var prefixPart = token[(slashIndex + 1)..].Trim();
        if (!IPAddress.TryParse(ipPart, out var baseIp)
            || !int.TryParse(prefixPart, out var prefixLen))
        {
            return false;
        }

        var normBase = baseIp.IsIPv4MappedToIPv6 ? baseIp.MapToIPv4() : baseIp;
        var maxPrefix = normBase.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (prefixLen < 0 || prefixLen > maxPrefix)
        {
            return false;
        }

        network = new IPNetwork(normBase, prefixLen);
        canonical = $"{normBase}/{prefixLen}";
        return true;
    }
}
