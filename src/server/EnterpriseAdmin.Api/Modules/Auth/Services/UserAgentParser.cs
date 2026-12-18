using System.Text.RegularExpressions;

namespace EnterpriseAdmin.Api.Modules.Auth.Services;

public sealed record ParsedUserAgent(string Browser, string OperatingSystem, string DeviceSummary);

public static partial class UserAgentParser
{
    public static ParsedUserAgent Parse(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return new("Unknown", "Unknown", "Unknown / Unknown");
        }

        var browser = ParseBrowser(userAgent);
        var os = ParseOperatingSystem(userAgent);
        var summary = $"{browser} / {os}";
        if (summary.Length > 128)
        {
            summary = summary[..128];
        }

        return new(Truncate(browser, 64), Truncate(os, 64), summary);
    }

    private static string ParseBrowser(string ua)
    {
        if (EdgeRegex().Match(ua) is { Success: true } edge)
            return $"Edge {edge.Groups[1].Value}";
        if (OperaRegex().Match(ua) is { Success: true } opera)
            return $"Opera {opera.Groups[1].Value}";
        if (ChromeRegex().Match(ua) is { Success: true } chrome && !ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase))
            return $"Chrome {chrome.Groups[1].Value}";
        if (FirefoxRegex().Match(ua) is { Success: true } firefox)
            return $"Firefox {firefox.Groups[1].Value}";
        if (ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase))
        {
            var version = SafariVersionRegex().Match(ua);
            return version.Success ? $"Safari {version.Groups[1].Value}" : "Safari";
        }
        if (ua.Contains("curl/", StringComparison.OrdinalIgnoreCase))
            return "curl";
        if (ua.Contains("PostmanRuntime/", StringComparison.OrdinalIgnoreCase))
            return "Postman";
        return "Browser";
    }

    private static string ParseOperatingSystem(string ua)
    {
        if (ua.Contains("Windows NT 10.0", StringComparison.OrdinalIgnoreCase))
            return "Windows";
        if (ua.Contains("Windows NT 6.3", StringComparison.OrdinalIgnoreCase))
            return "Windows 8.1";
        if (ua.Contains("Windows NT 6.1", StringComparison.OrdinalIgnoreCase))
            return "Windows 7";
        if (ua.Contains("Windows", StringComparison.OrdinalIgnoreCase))
            return "Windows";
        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase))
            return "iOS (iPhone)";
        if (ua.Contains("iPad", StringComparison.OrdinalIgnoreCase))
            return "iPadOS";
        if (ua.Contains("Android", StringComparison.OrdinalIgnoreCase))
            return "Android";
        if (ua.Contains("Mac OS X", StringComparison.OrdinalIgnoreCase) || ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase))
            return "macOS";
        if (ua.Contains("Linux", StringComparison.OrdinalIgnoreCase))
            return "Linux";
        return "Unknown OS";
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    [GeneratedRegex(@"Edg(?:A|iOS)?/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex EdgeRegex();

    [GeneratedRegex(@"OPR/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex OperaRegex();

    [GeneratedRegex(@"(?:Chrome|CriOS)/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex ChromeRegex();

    [GeneratedRegex(@"(?:Firefox|FxiOS)/(\d+)", RegexOptions.IgnoreCase)]
    private static partial Regex FirefoxRegex();

    [GeneratedRegex(@"Version/(\d+(?:\.\d+)?)", RegexOptions.IgnoreCase)]
    private static partial Regex SafariVersionRegex();
}
