using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace EnterpriseAdmin.Api.Modules.Logging.Domain.Policies;

/// <summary>
/// Pure domain masking & truncation engine (zero ASP.NET Core / EF Core dependencies).
/// Masks credentials, tokens, headers, query parameters, connection strings, and sensitive JSON fields.
/// </summary>
public static partial class SensitiveDataMasker
{
    public const string Placeholder = "***";

    private static readonly JsonSerializerOptions SafeJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly string[] SensitiveKeyFragments =
    [
        "password",
        "passwd",
        "pwd",
        "secret",
        "token",
        "apikey",
        "api_key",
        "accesskey",
        "access_key",
        "authorization",
        "cookie",
        "securitystamp",
        "concurrencystamp",
        "privatekey",
        "private_key",
        "credential",
        "sessionkey",
        "csrf",
        "refresh"
    ];

    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        foreach (var fragment in SensitiveKeyFragments)
        {
            if (key.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string? MaskFieldValue(string? fieldName, string? rawValue, int maxLength = 2000)
    {
        if (rawValue is null)
        {
            return null;
        }

        if (IsSensitiveKey(fieldName))
        {
            return Placeholder;
        }

        return MaskText(rawValue, maxLength);
    }

    public static string? MaskQueryString(string? rawQueryString, int maxLength = 1000)
    {
        if (string.IsNullOrWhiteSpace(rawQueryString))
        {
            return null;
        }

        var trimmed = rawQueryString.Trim();
        if (trimmed == "?")
        {
            return null;
        }

        var body = trimmed.StartsWith('?') ? trimmed[1..] : trimmed;
        var segments = body.Split('&', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return null;
        }

        var parts = new List<string>(segments.Length);
        foreach (var segment in segments)
        {
            var eqIdx = segment.IndexOf('=');
            if (eqIdx < 0)
            {
                var keyOnly = Uri.UnescapeDataString(segment);
                parts.Add(IsSensitiveKey(keyOnly) ? $"{keyOnly}={Placeholder}" : segment);
                continue;
            }

            var rawKey = segment[..eqIdx];
            var rawVal = segment[(eqIdx + 1)..];
            var decodedKey = SafeUnescape(rawKey);
            if (IsSensitiveKey(decodedKey))
            {
                parts.Add($"{rawKey}={Placeholder}");
            }
            else
            {
                var maskedVal = MaskInlineSecrets(SafeUnescape(rawVal));
                parts.Add($"{rawKey}={maskedVal}");
            }
        }

        return Truncate("?" + string.Join('&', parts), maxLength);
    }

    public static string? MaskUrl(string? rawUrl, int maxLength = 1000)
    {
        if (string.IsNullOrWhiteSpace(rawUrl))
        {
            return null;
        }

        var qIdx = rawUrl.IndexOf('?');
        if (qIdx < 0)
        {
            return Truncate(rawUrl, maxLength);
        }

        var basePart = rawUrl[..qIdx];
        var queryPart = MaskQueryString(rawUrl[qIdx..], maxLength);
        return Truncate(basePart + (queryPart ?? string.Empty), maxLength);
    }

    public static string? MaskJsonOrText(string? rawText, int maxLength = 2048)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return null;
        }

        var trimmed = rawText.Trim();
        if (trimmed[0] is '{' or '[')
        {
            try
            {
                var node = JsonNode.Parse(trimmed);
                if (node is not null)
                {
                    RedactNode(node);
                    return Truncate(node.ToJsonString(SafeJsonOptions), maxLength);
                }
            }
            catch (JsonException)
            {
                // Fall back to text masking when payload is truncated or non-JSON.
            }
        }

        return MaskText(trimmed, maxLength);
    }

    public static string? SerializeMaskedObject(object? payload, int maxLength = 4000)
    {
        if (payload is null)
        {
            return null;
        }

        if (payload is string raw)
        {
            return MaskJsonOrText(raw, maxLength);
        }

        try
        {
            var node = JsonSerializer.SerializeToNode(payload, SafeJsonOptions);
            if (node is null)
            {
                return MaskText(payload.ToString(), maxLength);
            }

            RedactNode(node);
            return Truncate(node.ToJsonString(SafeJsonOptions), maxLength);
        }
        catch
        {
            return MaskText(payload.ToString(), maxLength);
        }
    }

    public static string? MaskText(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }

        return Truncate(MaskInlineSecrets(value), maxLength);
    }

    public static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return maxLength <= 3 ? value[..maxLength] : string.Concat(value.AsSpan(0, maxLength - 3), "...");
    }

    private static string MaskInlineSecrets(string input)
    {
        var masked = BearerTokenRegex().Replace(input, $"$1 {Placeholder}");
        masked = ConnectionSecretRegex().Replace(masked, $"$1={Placeholder}");
        masked = KeyValueSecretRegex().Replace(masked, $"$1{Placeholder}");
        return masked;
    }

    private static void RedactNode(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var key in obj.Select(kv => kv.Key).ToArray())
                {
                    if (IsSensitiveKey(key))
                    {
                        obj[key] = Placeholder;
                    }
                    else
                    {
                        var child = obj[key];
                        if (child is JsonValue jv && jv.TryGetValue<string>(out var str))
                        {
                            var masked = MaskInlineSecrets(str);
                            if (!ReferenceEquals(masked, str) && !string.Equals(masked, str, StringComparison.Ordinal))
                            {
                                obj[key] = masked;
                            }
                        }
                        else
                        {
                            RedactNode(child);
                        }
                    }
                }
                break;

            case JsonArray arr:
                foreach (var item in arr)
                {
                    RedactNode(item);
                }
                break;
        }
    }

    private static string SafeUnescape(string value)
    {
        try
        {
            return Uri.UnescapeDataString(value);
        }
        catch
        {
            return value;
        }
    }

    [GeneratedRegex(@"\b(Bearer|Basic)\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)\b(Password|Pwd|Secret|Token|ApiKey)\s*=\s*[^;\r\n&\s]+")]
    private static partial Regex ConnectionSecretRegex();

    [GeneratedRegex(@"(?i)(""(?:password|secret|token|apiKey|accessToken|refreshToken|authorization)""\s*:\s*"")[^""]*")]
    private static partial Regex KeyValueSecretRegex();
}

/// <summary>
/// Pure device/browser/OS classifier extending basic UA parsing with device category classification.
/// </summary>
public static partial class DeviceClassifier
{
    public sealed record DeviceInfo(string Browser, string OperatingSystem, string DeviceType);

    public static DeviceInfo Classify(string? userAgent)
    {
        if (string.IsNullOrWhiteSpace(userAgent))
        {
            return new("Unknown", "Unknown", DeviceTypes.Unknown);
        }

        var browser = ParseBrowser(userAgent);
        var os = ParseOs(userAgent);
        var deviceType = ParseDeviceType(userAgent, browser);
        return new(
            SensitiveDataMasker.Truncate(browser, 64) ?? "Unknown",
            SensitiveDataMasker.Truncate(os, 64) ?? "Unknown",
            deviceType);
    }

    private static string ParseBrowser(string ua)
    {
        if (EdgeRegex().Match(ua) is { Success: true } edge) return $"Edge {edge.Groups[1].Value}";
        if (OperaRegex().Match(ua) is { Success: true } opera) return $"Opera {opera.Groups[1].Value}";
        if (ChromeRegex().Match(ua) is { Success: true } chrome && !ua.Contains("Edg/", StringComparison.OrdinalIgnoreCase))
            return $"Chrome {chrome.Groups[1].Value}";
        if (FirefoxRegex().Match(ua) is { Success: true } firefox) return $"Firefox {firefox.Groups[1].Value}";
        if (ua.Contains("Safari/", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Chrome/", StringComparison.OrdinalIgnoreCase))
        {
            var version = SafariVersionRegex().Match(ua);
            return version.Success ? $"Safari {version.Groups[1].Value}" : "Safari";
        }
        if (ua.Contains("curl/", StringComparison.OrdinalIgnoreCase)) return "curl";
        if (ua.Contains("PostmanRuntime/", StringComparison.OrdinalIgnoreCase)) return "Postman";
        if (ua.Contains("HttpClient", StringComparison.OrdinalIgnoreCase) || ua.Contains("dotnet", StringComparison.OrdinalIgnoreCase))
            return "HttpClient";
        return "Browser";
    }

    private static string ParseOs(string ua)
    {
        if (ua.Contains("Windows NT 10.0", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (ua.Contains("Windows NT 6.3", StringComparison.OrdinalIgnoreCase)) return "Windows 8.1";
        if (ua.Contains("Windows NT 6.1", StringComparison.OrdinalIgnoreCase)) return "Windows 7";
        if (ua.Contains("Windows", StringComparison.OrdinalIgnoreCase)) return "Windows";
        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase)) return "iOS";
        if (ua.Contains("iPad", StringComparison.OrdinalIgnoreCase)) return "iPadOS";
        if (ua.Contains("Android", StringComparison.OrdinalIgnoreCase)) return "Android";
        if (ua.Contains("Mac OS X", StringComparison.OrdinalIgnoreCase) || ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase))
            return "macOS";
        if (ua.Contains("Linux", StringComparison.OrdinalIgnoreCase)) return "Linux";
        return "Unknown OS";
    }

    private static string ParseDeviceType(string ua, string browser)
    {
        if (ua.Contains("bot", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("spider", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("crawler", StringComparison.OrdinalIgnoreCase))
            return DeviceTypes.Bot;

        if (browser is "curl" or "Postman" or "HttpClient"
            || ua.Contains("python-requests", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("axios/", StringComparison.OrdinalIgnoreCase))
            return DeviceTypes.ApiClient;

        if (ua.Contains("iPad", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("Tablet", StringComparison.OrdinalIgnoreCase)
            || (ua.Contains("Android", StringComparison.OrdinalIgnoreCase) && !ua.Contains("Mobile", StringComparison.OrdinalIgnoreCase)))
            return DeviceTypes.Tablet;

        if (ua.Contains("iPhone", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("Mobile", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("Android", StringComparison.OrdinalIgnoreCase))
            return DeviceTypes.Mobile;

        if (ua.Contains("Windows", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("Macintosh", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("Mac OS X", StringComparison.OrdinalIgnoreCase)
            || ua.Contains("Linux", StringComparison.OrdinalIgnoreCase))
            return DeviceTypes.Desktop;

        return DeviceTypes.Unknown;
    }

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

/// <summary>
/// Deduplicates exceptions across GlobalExceptionHandler, Hangfire, CAP, OutboundHttp, and ILoggerProvider.
/// </summary>
public static class ExceptionDeduplicator
{
    private const string DataKey = "ea.logging.exception.captured";

    public static bool TryMarkCaptured(Exception? exception)
    {
        if (exception is null) return false;
        try
        {
            if (exception.Data.Contains(DataKey)) return false;
            exception.Data[DataKey] = true;
            return true;
        }
        catch
        {
            return true;
        }
    }

    public static void MarkCaptured(Exception? exception) => _ = TryMarkCaptured(exception);
}
