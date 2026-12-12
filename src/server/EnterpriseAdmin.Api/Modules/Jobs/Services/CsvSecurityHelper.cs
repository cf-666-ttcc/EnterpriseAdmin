using System.Text;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

/// <summary>
/// Provides CSV escaping with spreadsheet formula-injection neutralization (=, +, -, @, \t, \r).
/// </summary>
public static class CsvSecurityHelper
{
    private static readonly char[] FormulaPrefixes = ['=', '+', '-', '@', '\t', '\r'];

    public static string EscapeCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sanitized = value;
        if (FormulaPrefixes.Contains(sanitized[0]))
        {
            sanitized = "'" + sanitized;
        }

        if (sanitized.Contains(',') || sanitized.Contains('"') || sanitized.Contains('\n') || sanitized.Contains('\r'))
        {
            return $"\"{sanitized.Replace("\"", "\"\"")}\"";
        }

        return sanitized;
    }

    public static string BuildRow(params string?[] cells) =>
        string.Join(",", cells.Select(EscapeCell));

    public static byte[] BuildUtf8Csv(IEnumerable<string> lines)
    {
        var sb = new StringBuilder();
        foreach (var line in lines)
        {
            sb.AppendLine(line);
        }
        // UTF-8 BOM for Excel compatibility
        var bom = Encoding.UTF8.GetPreamble();
        var body = Encoding.UTF8.GetBytes(sb.ToString());
        var result = new byte[bom.Length + body.Length];
        Buffer.BlockCopy(bom, 0, result, 0, bom.Length);
        Buffer.BlockCopy(body, 0, result, bom.Length, body.Length);
        return result;
    }
}
