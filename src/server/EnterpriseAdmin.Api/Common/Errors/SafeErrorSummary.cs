using System.Text.RegularExpressions;

namespace EnterpriseAdmin.Api.Common.Errors;

/// <summary>
/// Produces safe, bounded error summaries for persisted job/schedule records and API responses,
/// preventing raw exception stacks, SQL fragments, credentials, tokens, or raw file payloads from leaking.
/// </summary>
public static partial class SafeErrorSummary
{
    public const int DefaultMaxLength = 300;
    public const string GenericJobExecutionFailure = "后台任务执行异常，请根据 TraceId 查看服务端运行日志";
    public const string GenericScheduleExecutionFailure = "定时任务触发异常，请根据 TraceId 查看服务端运行日志";

    private static readonly string[] ForbiddenMarkers =
    [
        "--- end of stack trace",
        "stacktrace",
        "system.",
        "microsoft.",
        "npgsql.",
        "postgres",
        "sqlstate",
        "select ",
        "insert into ",
        "update ",
        "delete from ",
        "password=",
        "pwd=",
        "bearer ",
        "authorization:",
        "cookie:",
        "set-cookie",
        "token=",
        "secret=",
        "apikey=",
        "api_key=",
        "-----begin ",
        "connectionstring"
    ];

    public static string Sanitize(string? raw, string fallback, int maxLength = DefaultMaxLength)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var collapsed = WhitespaceRegex().Replace(raw, " ").Trim();
        if (collapsed.Length == 0)
        {
            return fallback;
        }

        foreach (var marker in ForbiddenMarkers)
        {
            if (collapsed.Contains(marker, StringComparison.OrdinalIgnoreCase))
            {
                return fallback;
            }
        }

        if (StackFrameRegex().IsMatch(collapsed) || FilePathRegex().IsMatch(collapsed))
        {
            return fallback;
        }

        return collapsed.Length <= maxLength ? collapsed : collapsed[..maxLength];
    }

    public static string? SanitizeNullable(string? raw, string fallback, int maxLength = DefaultMaxLength) =>
        string.IsNullOrWhiteSpace(raw) ? null : Sanitize(raw, fallback, maxLength);

    [GeneratedRegex(@"[\r\n\t\x00-\x1F]+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\bat\s+[A-Za-z0-9_.]+\(", RegexOptions.CultureInvariant)]
    private static partial Regex StackFrameRegex();

    [GeneratedRegex(@"(?:[A-Za-z]:\\|/(?:var|etc|home|app|usr|opt)/)", RegexOptions.CultureInvariant)]
    private static partial Regex FilePathRegex();
}
