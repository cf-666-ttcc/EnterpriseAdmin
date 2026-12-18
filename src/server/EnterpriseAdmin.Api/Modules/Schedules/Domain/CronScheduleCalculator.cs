using System.Globalization;
using CronExpressionDescriptor;
using Cronos;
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
    CronExpression Expression,
    bool[] DaysOfWeek,
    string DescriptionZh,
    string DescriptionEn);

/// <summary>
/// Five-field minute-level Cron parser and IANA DST-aware occurrence calculator powered by
/// Cronos and CronExpressionDescriptor, shared identically by POST /schedules/preview and ScheduleProcessor.
/// </summary>
public static class CronScheduleCalculator
{
    private static readonly Options DescribeZhOptions = new()
    {
        Locale = "zh-Hans",
        Use24HourTimeFormat = true,
        ThrowExceptionOnParseError = false
    };

    private static readonly Options DescribeEnOptions = new()
    {
        Locale = "en",
        Use24HourTimeFormat = true,
        ThrowExceptionOnParseError = false
    };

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

        EnsureNoInvertedNumericRanges(parts);

        var normalized = string.Join(' ', parts);
        CronExpression expression;
        try
        {
            expression = CronExpression.Parse(normalized, CronFormat.Standard);
        }
        catch (CronFormatException ex)
        {
            throw InvalidCron($"Cron 表达式格式无效：{ex.Message}");
        }

        var daysOfWeek = ResolveDaysOfWeekMask(parts[4]);
        var zh = ExpressionDescriptor.GetDescription(normalized, DescribeZhOptions);
        var en = ExpressionDescriptor.GetDescription(normalized, DescribeEnOptions);

        return new ParsedCronExpression(
            normalized,
            expression,
            daysOfWeek,
            zh,
            en);
    }

    /// <summary>
    /// Computes the next sequence of occurrences strictly after <paramref name="afterUtc"/>.
    /// Uses Cronos for O(1) wall-clock bitmask stepping while explicitly surfacing DST spring-forward
    /// nonexistent local wall times as <see cref="CronOccurrenceKind.SkippedDstGap"/> and firing
    /// fall-back ambiguous wall times ONCE at the first (DST / larger UTC offset) occurrence.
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

        // Start 2 hours earlier in local wall-clock time so fall-back ambiguous times are evaluated cleanly,
        // then filter strictly by slotUtc > utcAnchor.
        var searchStartUtc = utcAnchor.AddHours(-2);
        var startLocal = TimeZoneInfo.ConvertTimeFromUtc(searchStartUtc, tz);
        var wallCursorUtc = new DateTime(startLocal.Year, startLocal.Month, startLocal.Day, startLocal.Hour, startLocal.Minute, 0, DateTimeKind.Utc)
            .AddMinutes(-1);
        var maxWallUtc = wallCursorUtc.AddYears(4);
        var emittedSlots = new HashSet<DateTime>();

        while (fireCount < maxFireCount)
        {
            var nextWall = cron.Expression.GetNextOccurrence(wallCursorUtc, TimeZoneInfo.Utc, inclusive: false);
            if (nextWall is null || nextWall.Value > maxWallUtc)
            {
                break;
            }

            wallCursorUtc = nextWall.Value;
            var local = DateTime.SpecifyKind(wallCursorUtc, DateTimeKind.Unspecified);

            if (tz.IsInvalidTime(local))
            {
                var gapUtc = ResolveDstGapTransitionUtc(local, tz);
                if (gapUtc > utcAnchor && emittedSlots.Add(gapUtc) && includeSkippedDstGaps)
                {
                    results.Add(new CronOccurrence(
                        gapUtc,
                        local,
                        CronOccurrenceKind.SkippedDstGap,
                        $"夏令时前跳，当地时间 {local:yyyy-MM-dd HH:mm} 不存在，该次跳过"));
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

    private static void EnsureNoInvertedNumericRanges(string[] parts)
    {
        foreach (var field in parts)
        {
            foreach (var segment in field.Split(',', StringSplitOptions.TrimEntries))
            {
                var rangePart = segment.Split('/')[0];
                if (!rangePart.Contains('-', StringComparison.Ordinal))
                {
                    continue;
                }

                var bounds = rangePart.Split('-');
                if (bounds.Length == 2
                    && int.TryParse(bounds[0], NumberStyles.None, CultureInfo.InvariantCulture, out var start)
                    && int.TryParse(bounds[1], NumberStyles.None, CultureInfo.InvariantCulture, out var end)
                    && start > end)
                {
                    throw InvalidCron($"Cron 字段范围起点大于终点：{segment}");
                }
            }
        }
    }

    private static bool[] ResolveDaysOfWeekMask(string dowField)
    {
        var mask = new bool[7];
        var probe = CronExpression.Parse($"0 0 * * {dowField}", CronFormat.Standard);
        // 2026-01-04 is a Sunday (DayOfWeek == 0); test 7 consecutive days via Cronos.
        var baseSunday = new DateTime(2026, 1, 4, 0, 0, 0, DateTimeKind.Utc);
        for (var i = 0; i < 7; i++)
        {
            var target = baseSunday.AddDays(i);
            var next = probe.GetNextOccurrence(target.AddMinutes(-1), TimeZoneInfo.Utc, inclusive: false);
            mask[i] = next == target;
        }
        return mask;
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

    private static ApiException InvalidCron(string message) =>
        ApiException.BadRequest("INVALID_CRON_EXPRESSION", message,
            new Dictionary<string, string[]> { ["cronExpression"] = [message] });
}
