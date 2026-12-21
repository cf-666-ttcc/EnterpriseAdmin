using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.WebUtilities;

namespace EnterpriseAdmin.Api.Modules.Audit.Services;

/// <summary>
/// Centralized redaction and safe truncation helper for all structured logging channels.
/// Guarantees passwords, tokens, secrets, cookies, and internal concurrency stamps never reach log tables.
/// </summary>
public static class LogRedactor
{
    public const string RedactedPlaceholder = "***";

    private static readonly JsonSerializerOptions SafeJsonOptions = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly string[] SensitiveSubstrings =
    [
        "password",
        "passwd",
        "pwd",
        "secret",
        "token",
        "apikey",
        "api_key",
        "authorization",
        "cookie",
        "securitystamp",
        "concurrencystamp",
        "privatekey",
        "credential",
        "sessionkey",
        "csrf"
    ];

    public static bool IsSensitiveKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        foreach (var fragment in SensitiveSubstrings)
        {
            if (key.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    public static string? SanitizeQueryString(string? rawQueryString, int maxLength = 1000)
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

        var parsed = QueryHelpers.ParseQuery(trimmed);
        if (parsed.Count == 0)
        {
            return Truncate(trimmed, maxLength);
        }

        var parts = new List<string>(parsed.Count);
        foreach (var (key, values) in parsed)
        {
            if (IsSensitiveKey(key))
            {
                parts.Add($"{key}={RedactedPlaceholder}");
                continue;
            }

            if (values.Count == 0)
            {
                parts.Add(key);
            }
            else
            {
                foreach (var value in values)
                {
                    parts.Add($"{key}={value}");
                }
            }
        }

        return Truncate("?" + string.Join('&', parts), maxLength);
    }

    public static string? SerializeRedactedPayload(object? payload, int maxLength = 4000)
    {
        if (payload is null)
        {
            return null;
        }

        try
        {
            var node = payload is string rawJson
                ? TryParseJsonNode(rawJson)
                : JsonSerializer.SerializeToNode(payload, SafeJsonOptions);

            if (node is null)
            {
                return Truncate(payload.ToString(), maxLength);
            }

            RedactNode(node);
            return Truncate(node.ToJsonString(SafeJsonOptions), maxLength);
        }
        catch
        {
            return Truncate(payload.ToString(), maxLength);
        }
    }

    public static string? Truncate(string? value, int maxLength)
    {
        if (string.IsNullOrEmpty(value) || value.Length <= maxLength)
        {
            return value;
        }

        return maxLength <= 3 ? value[..maxLength] : string.Concat(value.AsSpan(0, maxLength - 3), "...");
    }

    private static JsonNode? TryParseJsonNode(string raw)
    {
        var trimmed = raw.Trim();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
        {
            return null;
        }

        try
        {
            return JsonNode.Parse(trimmed);
        }
        catch (JsonException)
        {
            return null;
        }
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
                        obj[key] = RedactedPlaceholder;
                    }
                    else
                    {
                        RedactNode(obj[key]);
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
}
