using System.Globalization;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

internal static class CronHelper
{
    public static bool TryValidate(string cron, out string? error)
    {
        if (!TryParse(cron, out _, out error))
        {
            return false;
        }
        error = null;
        return true;
    }

    public static DateTime? TryGetNextOccurrenceUtc(string cron, string timezoneId, DateTime fromUtc)
    {
        if (!TryParse(cron, out var schedule, out _))
        {
            return null;
        }

        TimeZoneInfo tz;
        try
        {
            tz = TimeZoneInfo.FindSystemTimeZoneById(timezoneId);
        }
        catch (TimeZoneNotFoundException)
        {
            return null;
        }

        var utcStart = new DateTime(fromUtc.Year, fromUtc.Month, fromUtc.Day, fromUtc.Hour, fromUtc.Minute, 0, DateTimeKind.Utc)
            .AddMinutes(1);
        var limit = utcStart.AddYears(1);

        var cursorUtc = utcStart;
        while (cursorUtc <= limit)
        {
            var local = TimeZoneInfo.ConvertTimeFromUtc(cursorUtc, tz);
            if (schedule.Matches(local))
            {
                return cursorUtc;
            }

            cursorUtc = cursorUtc.AddMinutes(1);
        }

        return null;
    }

    private sealed record ParsedCron(
        bool[] Minutes,
        bool[] Hours,
        bool[] DaysOfMonth,
        bool[] Months,
        bool[] DaysOfWeek,
        bool DayOfMonthRestricted,
        bool DayOfWeekRestricted)
    {
        public bool Matches(DateTime local)
        {
            if (!Months[local.Month] || !Hours[local.Hour] || !Minutes[local.Minute])
            {
                return false;
            }

            var dow = (int)local.DayOfWeek;
            if (DayOfMonthRestricted && DayOfWeekRestricted)
            {
                return DaysOfMonth[local.Day] || DaysOfWeek[dow];
            }

            return DaysOfMonth[local.Day] && DaysOfWeek[dow];
        }
    }

    private static bool TryParse(string cron, out ParsedCron parsed, out string? error)
    {
        parsed = null!;
        if (string.IsNullOrWhiteSpace(cron))
        {
            error = "Cron 表达式不能为空";
            return false;
        }

        var parts = cron.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5)
        {
            error = "仅支持标准 5 段 Cron 表达式（分 时 日 月 周）";
            return false;
        }

        if (!TryParseField(parts[0], 0, 59, false, out var minutes, out var _) ||
            !TryParseField(parts[1], 0, 23, false, out var hours, out var _) ||
            !TryParseField(parts[2], 1, 31, false, out var doms, out var domRestricted) ||
            !TryParseField(parts[3], 1, 12, false, out var months, out var _) ||
            !TryParseField(parts[4], 0, 7, true, out var dows, out var dowRestricted))
        {
            error = "Cron 表达式格式无效，请检查各字段取值范围";
            return false;
        }

        parsed = new ParsedCron(minutes, hours, doms, months, dows, domRestricted, dowRestricted);
        error = null;
        return true;
    }

    private static bool TryParseField(
        string field,
        int min,
        int max,
        bool wrapSunday,
        out bool[] values,
        out bool restricted)
    {
        values = new bool[max + 1];
        restricted = field != "*";

        foreach (var token in field.Split(',', StringSplitOptions.TrimEntries))
        {
            if (string.IsNullOrEmpty(token)) return false;

            var slashParts = token.Split('/');
            if (slashParts.Length > 2) return false;

            var step = 1;
            if (slashParts.Length == 2 && (!int.TryParse(slashParts[1], CultureInfo.InvariantCulture, out step) || step <= 0))
            {
                return false;
            }

            int start;
            int end;
            var rangeExpr = slashParts[0];
            if (rangeExpr == "*")
            {
                start = min;
                end = max;
            }
            else if (rangeExpr.Contains('-', StringComparison.Ordinal))
            {
                var bounds = rangeExpr.Split('-');
                if (bounds.Length != 2 ||
                    !int.TryParse(bounds[0], CultureInfo.InvariantCulture, out start) ||
                    !int.TryParse(bounds[1], CultureInfo.InvariantCulture, out end) ||
                    start < min || end > max || start > end)
                {
                    return false;
                }
            }
            else
            {
                if (!int.TryParse(rangeExpr, CultureInfo.InvariantCulture, out start) || start < min || start > max)
                {
                    return false;
                }
                end = slashParts.Length == 2 ? max : start;
            }

            for (var v = start; v <= end; v += step)
            {
                values[wrapSunday && v == 7 ? 0 : v] = true;
            }
        }

        return values.Any(v => v);
    }
}

