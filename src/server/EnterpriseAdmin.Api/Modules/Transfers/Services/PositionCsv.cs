using System.Globalization;
using System.Text;
using CsvHelper;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Transfers.Dtos;

namespace EnterpriseAdmin.Api.Modules.Transfers.Services;

internal static class PositionCsv
{
    public const string Version = "positions-v1";
    public const string Header = "positionCode,positionName,departmentCode,sortOrder";
    private const int Limit = 1000;

    public static async Task<(List<SourceRow> Rows, RowError[] Errors)> ValidateAsync(
        IPositionOperations positions, Stream stream, EffectiveDataScope scope, CancellationToken ct)
    {
        var records = new List<(long Line, string[] Fields)>();
        var errors = new List<RowError>();
        var expectedHeader = Header.Split(',');
        var headerMalformed = false;

        var options = new CsvReaderOptions
        {
            Separator = ',',
            HasHeader = false,
            Mode = CsvMode.Rfc4180,
            SkipEmptyLines = true,
            TrackLineNumbers = true,
            TrimWhitespace = false,
            FormatProvider = CultureInfo.InvariantCulture,
            MalformedData = CsvMalformedDataHandling.Skip,
            OnMalformedRecord = malformed =>
            {
                if (malformed.LineNumber <= 1)
                {
                    headerMalformed = true;
                    return;
                }
                if (records.Count >= Limit)
                {
                    throw ApiException.BadRequest("CSV_LIMIT", $"请分批上传，每批最多 {Limit} 行");
                }
                long badLine = Math.Max(2, malformed.LineNumber);
                records.Add((badLine, []));
                errors.Add(new(badLine, "CSV", "QUOTES", "请检查双引号配对"));
            },
        };

        try
        {
            using var textReader = new StreamReader(stream, new UTF8Encoding(true, true), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            await using var reader = CsvReader.Create(textReader, options, leaveOpen: true);

            if (!await reader.ReadAsync(ct) || headerMalformed)
                throw ApiException.BadRequest("CSV_HEADER", "标题或版本不匹配，请使用岗位 v1 模板");

            var header = ReadFields(reader);
            if (!header.SequenceEqual(expectedHeader))
                throw ApiException.BadRequest("CSV_HEADER", "标题或版本不匹配，请使用岗位 v1 模板");

            while (await reader.ReadAsync(ct))
            {
                ct.ThrowIfCancellationRequested();
                if (records.Count >= Limit)
                    throw ApiException.BadRequest("CSV_LIMIT", $"请分批上传，每批最多 {Limit} 行");

                long line = Math.Max(2, reader.LineNumber);
                var fields = ReadFields(reader);
                if (fields.Length == 1 && string.IsNullOrWhiteSpace(fields[0]))
                {
                    continue;
                }
                records.Add((line, fields));
                if (fields.Length != 4)
                    errors.Add(new(line, "CSV", "COLUMNS", "请填写四列，含逗号或换行的字段需加双引号"));
            }
        }
        catch (CsvFormatException)
        {
            throw ApiException.BadRequest("CSV_HEADER", "标题格式错误，请使用岗位 v1 模板");
        }
        catch (DecoderFallbackException)
        {
            throw ApiException.BadRequest("CSV_ENCODING", "请使用 UTF-8 编码");
        }
        if (records.Count == 0) throw ApiException.BadRequest("CSV_EMPTY", "请填写至少一行岗位");

        var data = records.Where(r => r.Fields.Length == 4).ToList();
        var departments = data.Select(r => r.Fields[2]).Where(d => !d.Contains('\0')).Distinct().ToArray();
        var codes = data.Select(r => r.Fields[0]).Where(c => !c.Contains('\0')).ToArray();
        var (map, used) = await positions.ResolveCodesAsync(
            new PositionCodeResolutionQuery(departments, codes, scope), ct);
        var duplicates = codes.GroupBy(c => c).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var rows = new List<SourceRow>();
        foreach (var (line, fields) in data)
        {
            var code = fields[0];
            if (code.Length is 0 or > 50) errors.Add(new(line, "positionCode", "CODE", "编码需为 1 至 50 个字符"));
            if (fields[1].Length is 0 or > 100) errors.Add(new(line, "positionName", "NAME", "名称需为 1 至 100 个字符"));
            if (used.Contains(code) || duplicates.Contains(code))
                errors.Add(new(line, "positionCode", "POSITION_CODE_EXISTS", "编码已存在或文件内重复，请更换"));
            if (!map.TryGetValue(fields[2], out var dept))
                errors.Add(new(line, "departmentCode", "DEPARTMENT", "请选择授权范围内的有效部门编码"));
            var sort = 0;
            if (fields[3].Length != 0 && (!int.TryParse(fields[3], NumberStyles.None, CultureInfo.InvariantCulture, out sort) || sort > 100000))
                errors.Add(new(line, "sortOrder", "SORT", "请输入 0 至 100000 的整数或留空"));
            for (var i = 0; i < 4; i++)
            {
                if (fields[i].Contains('\0') || fields[i] is ['=' or '+' or '-' or '@', ..])
                    errors.Add(new(line, expectedHeader[i], "TEXT", "请移除控制字符或公式前缀"));
            }
            rows.Add(new(line, new(code, fields[1], null, dept, sort)));
        }
        return (rows, errors.OrderBy(e => e.Line).ToArray());
    }

    private static string[] ReadFields(CsvReader reader)
    {
        var fields = new string[reader.FieldCount];
        for (var i = 0; i < fields.Length; i++)
        {
            fields[i] = reader.GetString(i);
        }
        return fields;
    }
}
