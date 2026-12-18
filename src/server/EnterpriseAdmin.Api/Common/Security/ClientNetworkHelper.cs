using System.Net;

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
}
