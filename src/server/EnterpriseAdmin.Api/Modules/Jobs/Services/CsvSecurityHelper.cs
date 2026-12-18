using System.Globalization;
using System.Text;
using CsvHelper;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

/// <summary>
/// Provides RFC 4180 CSV serialization via CsvHelper with spreadsheet formula-injection neutralization
/// (=, +, -, @, \t, \r, \n, including cells with leading whitespace before formula trigger characters).
/// </summary>
public static class CsvSecurityHelper
{
    private static readonly char[] FormulaPrefixes = ['=', '+', '-', '@', '\t', '\r', '\n'];

    private static readonly CsvWriterOptions WriterOptions = new()
    {
        Mode = CsvMode.Rfc4180,
        NewLine = "\r\n",
        // Run NeutralizeFormula explicitly before writing so cells with leading spaces
        // before formula triggers (e.g. " =CMD...") are also neutralized consistently.
        Injection = CsvInjection.None,
        ValidateFieldCount = false,
        FormatProvider = CultureInfo.InvariantCulture,
    };

    public static string NeutralizeFormula(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var trimmedStart = value.TrimStart(' ');
        if (FormulaPrefixes.Contains(value[0])
            || (trimmedStart.Length > 0 && FormulaPrefixes.Contains(trimmedStart[0])))
        {
            return "'" + value;
        }

        return value;
    }

    public static string EscapeCell(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        using var sw = new StringWriter(CultureInfo.InvariantCulture);
        using (var csv = CsvWriter.Create(sw, WriterOptions, leaveOpen: true))
        {
            csv.WriteField(NeutralizeFormula(value));
            csv.Flush();
        }
        return StripRecordTerminator(sw.ToString());
    }

    public static string BuildRow(params string?[] cells)
    {
        using var sw = new StringWriter(CultureInfo.InvariantCulture);
        using (var csv = CsvWriter.Create(sw, WriterOptions, leaveOpen: true))
        {
            foreach (var cell in cells)
            {
                csv.WriteField(NeutralizeFormula(cell));
            }
            csv.Flush();
        }
        return StripRecordTerminator(sw.ToString());
    }

    private static string StripRecordTerminator(string record) =>
        record.EndsWith("\r\n", StringComparison.Ordinal) ? record[..^2] : record;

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
