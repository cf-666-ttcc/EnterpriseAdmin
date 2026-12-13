using System.Text;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

/// <summary>
/// Provides CSV escaping with spreadsheet formula-injection neutralization (=, +, -, @, \t, \r, \n,
/// including cells with leading whitespace before formula trigger characters).
/// </summary>
public static class CsvSecurityHelper
{
    private static readonly char[] FormulaPrefixes = ['=', '+', '-', '@', '\t', '\r', '\n'];

    public static string EscapeCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var sanitized = value;
        var trimmedStart = sanitized.TrimStart(' ');
        if (FormulaPrefixes.Contains(sanitized[0])
            || (trimmedStart.Length > 0 && FormulaPrefixes.Contains(trimmedStart[0])))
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
        using var ms = new MemoryStream();
        WriteUtf8Csv(ms, lines);
        return ms.ToArray();
    }

    public static void WriteUtf8Csv(Stream destination, IEnumerable<string> lines)
    {
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        using var writer = new StreamWriter(destination, encoding, bufferSize: 16384, leaveOpen: true);
        writer.NewLine = "\r\n";
        foreach (var line in lines)
        {
            writer.WriteLine(line);
        }
        writer.Flush();
    }
}
