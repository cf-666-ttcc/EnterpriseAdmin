using System.Globalization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.System.Domain;

namespace EnterpriseAdmin.Api.Modules.Schedules.Domain;

public enum CronOccurrenceKind
{
    Fire = 0,
    SkippedDstGap = 1
}

public sealed record CronOccurrence(
    DateTime SlotUtc,
    DateTime LocalWallTime,
    CronOccurrenceKind Kind,
    string? Note = null);

public sealed record ParsedCronExpression(
    string Raw,
    bool[] Minutes,
    bool[] Hours,
    bool[] DaysOfMonth,
    bool[] Months,
    bool[] DaysOfWeek,
    bool DayOfMonthWildcard,
    bool DayOfWeekWildcard,
    string DescriptionZh,
    string DescriptionEn)
{
    public bool MatchesDate(int month, int day, DayOfWeek dow)
    {
        if (!Months[month]) return false;
        var dowNum = (int)dow; // Sunday=0 .. Saturday=6
        var domMatch = DaysOfMonth[day];
        var dowMatch = DaysOfWeek[dowNum];
        if (DayOfMonthWildcard && DayOfWeekWildcard) return true;
        if (DayOfMonthWildcard) return dowMatch;
        if (DayOfWeekWildcard) return domMatch;
        return domMatch || dowMatch;
    }
}

/// <summary>
/// Five-field minute-level Cron parser and IANA DST-aware occurrence calculator
/// shared identically by POST /schedules/preview and ScheduleProcessor.
/// </summary>
public static class CronScheduleCalculator
{
    public static TimeZoneInfo ResolveTimeZone(string rawTimezone)
    {
        if (!SystemSettingValidator.TryNormalizeIanaTimezone(rawTimezone, out var iana))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "无效的 IANA 时区标识（例如 Asia/Shanghai、America/Los_Angeles、UTC）",
                new Dictionary<string, string[]> { ["timezone"] = ["无效的 IANA 时区标识"] });
        }

        return TimeZoneInfo.FindSystemTimeZoneById(iana);
    }

    public static ParsedCronExpression Parse(string rawExpression)
    {
        if (string.IsNullOrWhiteSpace(rawExpression))
        {
            throw InvalidCron("Cron 表达式不能为空");
        }

        var parts = rawExpression.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 5)
        {
            throw InvalidCron("周期计划仅支持标准 5 段分钟级 Cron 表达式（分 时 日 月 星期）");
        }

        var minutes = ParseField(parts[0], 0, 59, "分钟", allowSevenAsZero: false);
        var hours = ParseField(parts[1], 0, 23, "小时", allowSevenAsZero: false);
        var dom = ParseField(parts[2], 1, 31, "日期", allowSevenAsZero: false);
        var months = ParseField(parts[3], 1, 12, "月份", allowSevenAsZero: false);
        var dow = ParseField(parts[4], 0, 6, "星期", allowSevenAsZero: true);

        var normalized = string.Join(' ', parts);
        var (zh, en) = Describe(parts);
        return new ParsedCronExpression(
            normalized,
            minutes,
            hours,
            dom,
            months,
            dow,
            parts[2] == "*",
            parts[4] == "*",
            zh,
            en);
    }

    /// <summary>
    /// Computes the next sequence of occurrences strictly after <paramref name="afterUtc"/>.
    /// DST spring-forward invalid local wall times produce a <see cref="CronOccurrenceKind.SkippedDstGap"/>
    /// entry anchored at the deterministic transition UTC instant; fall-back ambiguous wall times fire ONCE
    /// at the first (DST / larger UTC offset) occurrence.
    /// </summary>
    public static IReadOnlyList<CronOccurrence> GetNextOccurrences(
        ParsedCronExpression cron,
        TimeZoneInfo tz,
        DateTime afterUtc,
        int maxFireCount,
        bool includeSkippedDstGaps = true)
    {
        if (maxFireCount <= 0) return [];
        var utcAnchor = DateTime.SpecifyKind(afterUtc, DateTimeKind.Utc);
        var results = new List<CronOccurrence>();
        var fireCount = 0;

        // Determine starting local date/time safely by stepping 1 minute back in UTC
        // (covers fall-back ambiguity cleanly, then filter strictly by slotUtc > utcAnchor).
        var searchStartUtc = utcAnchor.AddHours(-2);
        var startLocal = TimeZoneInfo.ConvertTimeFromUtc(searchStartUtc, tz);
        var date = new DateOnly(startLocal.Year, startLocal.Month, startLocal.Day);
        var maxDate = date.AddYears(4);
        var emittedSlots = new HashSet<DateTime>();

        while (date <= maxDate && fireCount < maxFireCount)
        {
            if (!cron.MatchesDate(date.Month, date.Day, date.DayOfWeek))
            {
                date = date.AddDays(1);
                continue;
            }

            for (var hour = 0; hour < 24 && fireCount < maxFireCount; hour++)
            {
                if (!cron.Hours[hour]) continue;
                for (var minute = 0; minute < 60 && fireCount < maxFireCount; minute++)
                {
                    if (!cron.Minutes[minute]) continue;

                    var local = new DateTime(date.Year, date.Month, date.Day, hour, minute, 0, DateTimeKind.Unspecified);
                    if (tz.IsInvalidTime(local))
                    {
                        var gapUtc = ResolveDstGapTransitionUtc(local, tz);
                        if (gapUtc > utcAnchor && emittedSlots.Add(gapUtc))
                        {
                            if (includeSkippedDstGaps)
                            {
                                results.Add(new CronOccurrence(
                                    gapUtc,
                                    local,
                                    CronOccurrenceKind.SkippedDstGap,
                                    $"夏令时前跳，当地时间 {local:yyyy-MM-dd HH:mm} 不存在，该次跳过"));
                            }
                        }
                        continue;
                    }

                    DateTime slotUtc;
                    string? note = null;
                    if (tz.IsAmbiguousTime(local))
                    {
                        // Fire ONCE at the first occurrence (the DST offset, which is the larger offset from UTC).
                        var offsets = tz.GetAmbiguousTimeOffsets(local);
                        var firstOffset = offsets.Max();
                        slotUtc = DateTime.SpecifyKind(local - firstOffset, DateTimeKind.Utc);
                        note = $"夏令时回拨，当地时间 {local:yyyy-MM-dd HH:mm} 重复出现，仅在首次（UTC{FormatOffset(firstOffset)}）执行一次";
                    }
                    else
                    {
                        slotUtc = DateTime.SpecifyKind(local - tz.GetUtcOffset(local), DateTimeKind.Utc);
                    }

                    if (slotUtc <= utcAnchor || !emittedSlots.Add(slotUtc))
                    {
                        continue;
                    }

                    results.Add(new CronOccurrence(slotUtc, local, CronOccurrenceKind.Fire, note));
                    fireCount++;
                }
            }

            date = date.AddDays(1);
        }

        return results.OrderBy(o => o.SlotUtc).ToList();
    }

    public static CronOccurrence? GetNextOccurrence(
        ParsedCronExpression cron,
        TimeZoneInfo tz,
        DateTime afterUtc,
        bool includeSkippedDstGaps = true)
    {
        var list = GetNextOccurrences(cron, tz, afterUtc, 1, includeSkippedDstGaps);
        return list.Count > 0 ? list[0] : null;
    }

    public static DateTime? GetNextFireUtc(ParsedCronExpression cron, TimeZoneInfo tz, DateTime afterUtc)
    {
        var list = GetNextOccurrences(cron, tz, afterUtc, 1, includeSkippedDstGaps: false);
        return list.Count > 0 ? list[0].SlotUtc : null;
    }

    /// <summary>
    /// Computes the exact UTC instant at which a nonexistent DST spring-forward local time is passed
    /// (the spring-forward transition instant, deterministic for deduplication on (ScheduleId, ScheduledAtUtc)).
    /// </summary>
    private static DateTime ResolveDstGapTransitionUtc(DateTime invalidLocal, TimeZoneInfo tz)
    {
        // Step backward minute by minute (at most 180 minutes) to find the last valid pre-gap local minute.
        var cursor = invalidLocal;
        for (var i = 1; i <= 180; i++)
        {
            var prev = invalidLocal.AddMinutes(-i);
            if (!tz.IsInvalidTime(prev))
            {
                // The transition occurs right after prev (at prev + 1 minute in UTC using prev's offset).
                var prevUtc = DateTime.SpecifyKind(prev - tz.GetUtcOffset(prev), DateTimeKind.Utc);
                return prevUtc.AddMinutes(1);
            }
            cursor = prev;
        }
        return DateTime.SpecifyKind(cursor - tz.BaseUtcOffset, DateTimeKind.Utc);
    }

    private static string FormatOffset(TimeSpan offset)
    {
        var sign = offset < TimeSpan.Zero ? "-" : "+";
        var abs = offset.Duration();
        return $"{sign}{abs.Hours:00}:{abs.Minutes:00}";
    }

    private static bool[] ParseField(string field, int min, int max, string label, bool allowSevenAsZero)
    {
        var values = new bool[max + 1];
        var segments = field.Split(',', StringSplitOptions.TrimEntries);
        if (segments.Length == 0)
        {
            throw InvalidCron($"Cron {label} 字段无效：{field}");
        }

        foreach (var segment in segments)
        {
            if (string.IsNullOrEmpty(segment))
            {
                throw InvalidCron($"Cron {label} 字段包含空项：{field}");
            }

            var stepParts = segment.Split('/');
            if (stepParts.Length > 2)
            {
                throw InvalidCron($"Cron {label} 字段步长格式错误：{segment}");
            }

            var step = 1;
            if (stepParts.Length == 2)
            {
                if (!int.TryParse(stepParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out step) || step <= 0)
                {
                    throw InvalidCron($"Cron {label} 字段步长必须为正整数：{segment}");
                }
            }

            var rangePart = stepParts[0];
            int start;
            int end;
            if (rangePart == "*")
            {
                start = min;
                end = max;
            }
            else if (rangePart.Contains('-', StringComparison.Ordinal))
            {
                var bounds = rangePart.Split('-');
                if (bounds.Length != 2)
                {
                    throw InvalidCron($"Cron {label} 字段范围格式错误：{segment}");
                }
                start = ParseNumber(bounds[0], min, max, label, allowSevenAsZero);
                end = ParseNumber(bounds[1], min, max, label, allowSevenAsZero);
                if (allowSevenAsZero && bounds[1] == "7")
                {
                    // Allow e.g. 5-7 meaning Fri-Sun -> map 5,6,0
                    for (var v = start; v <= 7; v += step)
                    {
                        values[v == 7 ? 0 : v] = true;
                    }
                    continue;
                }
                if (start > end)
                {
                    throw InvalidCron($"Cron {label} 字段范围起点大于终点：{segment}");
                }
            }
            else
            {
                start = ParseNumber(rangePart, min, max, label, allowSevenAsZero);
                end = stepParts.Length == 2 ? max : start;
            }

            for (var v = start; v <= end; v += step)
            {
                values[v] = true;
            }
        }

        if (!values.Any(v => v))
        {
            throw InvalidCron($"Cron {label} 字段未匹配任何有效值：{field}");
        }

        return values;
    }

    private static int ParseNumber(string raw, int min, int max, string label, bool allowSevenAsZero)
    {
        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out var num))
        {
            throw InvalidCron($"Cron {label} 字段包含非数字：{raw}");
        }
        if (allowSevenAsZero && num == 7)
        {
            return 0;
        }
        if (num < min || num > max)
        {
            throw InvalidCron($"Cron {label} 字段超出范围 [{min}-{max}]：{raw}");
        }
        return num;
    }

    private static (string Zh, string En) Describe(string[] p)
    {
        var (min, hour, dom, mon, dow) = (p[0], p[1], p[2], p[3], p[4]);
        if (min == "*" && hour == "*" && dom == "*" && mon == "*" && dow == "*")
            return ("每分钟执行一次", "Every minute");
        if (min.StartsWith("*/", StringComparison.Ordinal) && hour == "*" && dom == "*" && mon == "*" && dow == "*")
            return ($"每隔 {min[2..]} 分钟执行一次", $"Every {min[2..]} minutes");
        if (int.TryParse(min, out var m) && int.TryParse(hour, out var h))
        {
            var hhmm = $"{h:00}:{m:00}";
            if (dom == "*" && mon == "*" && dow == "*")
                return ($"每天 {hhmm} 执行", $"Daily at {hhmm}");
            if (dom == "*" && mon == "*" && dow != "*")
                return ($"每周({dow}) {hhmm} 执行", $"Weekly ({dow}) at {hhmm}");
            if (dom != "*" && mon == "*" && dow == "*")
                return ($"每月 {dom} 日 {hhmm} 执行", $"Monthly on day {dom} at {hhmm}");
        }
        return ($"按 Cron [{string.Join(' ', p)}] 执行", $"Cron schedule [{string.Join(' ', p)}]");
    }

    private static ApiException InvalidCron(string message) =>
        ApiException.BadRequest("INVALID_CRON_EXPRESSION", message,
            new Dictionary<string, string[]> { ["cronExpression"] = [message] });
}
