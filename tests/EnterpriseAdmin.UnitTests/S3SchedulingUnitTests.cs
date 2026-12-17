using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Schedules.Domain;

namespace EnterpriseAdmin.UnitTests;

public sealed class S3SchedulingUnitTests
{
    [Fact]
    public void CronScheduleCalculator_StandardFiveFieldCron_ComputesExpectedUtcSlots()
    {
        var cron = CronScheduleCalculator.Parse("15 9 * * 1-5");
        var tz = CronScheduleCalculator.ResolveTimeZone("Asia/Shanghai");
        // Friday 2026-12-18 00:00:00Z = 08:00 CST
        var anchor = new DateTime(2026, 12, 18, 0, 0, 0, DateTimeKind.Utc);

        var occurrences = CronScheduleCalculator.GetNextOccurrences(cron, tz, anchor, maxFireCount: 3, includeSkippedDstGaps: true);

        Assert.Equal(3, occurrences.Count);
        Assert.All(occurrences, o => Assert.Equal(CronOccurrenceKind.Fire, o.Kind));
        // Fri Dec 18 09:15 CST -> 01:15Z
        Assert.Equal(new DateTime(2026, 12, 18, 1, 15, 0, DateTimeKind.Utc), occurrences[0].SlotUtc);
        // Mon Dec 21 09:15 CST -> 01:15Z (skips Sat/Sun)
        Assert.Equal(new DateTime(2026, 12, 21, 1, 15, 0, DateTimeKind.Utc), occurrences[1].SlotUtc);
        // Tue Dec 22 09:15 CST -> 01:15Z
        Assert.Equal(new DateTime(2026, 12, 22, 1, 15, 0, DateTimeKind.Utc), occurrences[2].SlotUtc);
    }

    [Fact]
    public void CronScheduleCalculator_LosAngelesSpringForward_RecordsSkippedDstGapAndContinuesOnPdt()
    {
        // In 2026, America/Los_Angeles springs forward on Sunday 2026-03-08 at 02:00 PST -> 03:00 PDT (10:00Z).
        var cron = CronScheduleCalculator.Parse("30 2 * * *");
        var tz = CronScheduleCalculator.ResolveTimeZone("America/Los_Angeles");
        var anchor = new DateTime(2026, 3, 7, 9, 0, 0, DateTimeKind.Utc); // 2026-03-07 01:00 PST

        var occurrences = CronScheduleCalculator.GetNextOccurrences(cron, tz, anchor, maxFireCount: 3, includeSkippedDstGaps: true);

        // Expect: Mar 7 Fire (10:30Z), Mar 8 SkippedDstGap (10:00Z), Mar 9 Fire (09:30Z), Mar 10 Fire (09:30Z)
        Assert.Equal(4, occurrences.Count);

        Assert.Equal(CronOccurrenceKind.Fire, occurrences[0].Kind);
        Assert.Equal(new DateTime(2026, 3, 7, 10, 30, 0, DateTimeKind.Utc), occurrences[0].SlotUtc);

        Assert.Equal(CronOccurrenceKind.SkippedDstGap, occurrences[1].Kind);
        Assert.Equal(new DateTime(2026, 3, 8, 10, 0, 0, DateTimeKind.Utc), occurrences[1].SlotUtc);
        Assert.Equal(new DateTime(2026, 3, 8, 2, 30, 0, DateTimeKind.Unspecified), occurrences[1].LocalWallTime);
        Assert.NotNull(occurrences[1].Note);

        Assert.Equal(CronOccurrenceKind.Fire, occurrences[2].Kind);
        Assert.Equal(new DateTime(2026, 3, 9, 9, 30, 0, DateTimeKind.Utc), occurrences[2].SlotUtc);

        Assert.Equal(CronOccurrenceKind.Fire, occurrences[3].Kind);
        Assert.Equal(new DateTime(2026, 3, 10, 9, 30, 0, DateTimeKind.Utc), occurrences[3].SlotUtc);
    }

    [Fact]
    public void CronScheduleCalculator_LosAngelesFallBack_FiresOnceAtPdtAndNeverDuplicatesAtPst()
    {
        // In 2026, America/Los_Angeles falls back on Sunday 2026-11-01: 01:30 occurs at 08:30Z (PDT) and 09:30Z (PST).
        var cron = CronScheduleCalculator.Parse("30 1 * * *");
        var tz = CronScheduleCalculator.ResolveTimeZone("America/Los_Angeles");
        var anchor = new DateTime(2026, 11, 1, 7, 0, 0, DateTimeKind.Utc); // 00:00 PDT

        var occurrences = CronScheduleCalculator.GetNextOccurrences(cron, tz, anchor, maxFireCount: 2, includeSkippedDstGaps: true);

        Assert.Equal(2, occurrences.Count);
        // First (and ONLY) fire on Nov 1 at 08:30Z (PDT, UTC-07:00)
        Assert.Equal(CronOccurrenceKind.Fire, occurrences[0].Kind);
        Assert.Equal(new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc), occurrences[0].SlotUtc);
        Assert.NotNull(occurrences[0].Note);

        // Next fire jumps directly to Nov 2 at 09:30Z (PST, UTC-08:00) — never 2026-11-01T09:30:00Z!
        Assert.Equal(CronOccurrenceKind.Fire, occurrences[1].Kind);
        Assert.Equal(new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc), occurrences[1].SlotUtc);

        // Asking for next fire right after 08:30Z must NOT return 09:30Z on the same day.
        var afterFirst = CronScheduleCalculator.GetNextFireUtc(cron, tz, new DateTime(2026, 11, 1, 8, 30, 0, DateTimeKind.Utc));
        Assert.Equal(new DateTime(2026, 11, 2, 9, 30, 0, DateTimeKind.Utc), afterFirst);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("* * * *")]          // 4 fields
    [InlineData("0 0 0 * * *")]      // 6 fields (seconds not allowed)
    [InlineData("60 * * * *")]       // minute out of range
    [InlineData("* 24 * * *")]       // hour out of range
    [InlineData("* * 0 * *")]        // dom out of range
    [InlineData("* * * 13 *")]       // month out of range
    [InlineData("* * * * 8")]        // dow out of range
    [InlineData("*/0 * * * *")]      // zero step
    [InlineData("10-5 * * * *")]     // inverted range
    public void CronScheduleCalculator_InvalidCron_ThrowsStructuredBadRequest(string raw)
    {
        var ex = Assert.Throws<ApiException>(() => CronScheduleCalculator.Parse(raw));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("INVALID_CRON_EXPRESSION", ex.Code);
    }

    [Theory]
    [InlineData("")]
    [InlineData("China Standard Time")]
    [InlineData("Pacific Standard Time")]
    [InlineData("Invalid/Timezone_Name")]
    public void CronScheduleCalculator_InvalidOrNonIanaTimezone_ThrowsValidationError(string rawTimezone)
    {
        var ex = Assert.Throws<ApiException>(() => CronScheduleCalculator.ResolveTimeZone(rawTimezone));
        Assert.Equal(400, ex.StatusCode);
        Assert.Equal("VALIDATION_ERROR", ex.Code);
    }

    [Fact]
    public void CronScheduleCalculator_SundaySevenAndRangeWrap_SupportedCleanly()
    {
        var cron = CronScheduleCalculator.Parse("0 8 * * 5-7");
        Assert.True(cron.DaysOfWeek[5]); // Friday
        Assert.True(cron.DaysOfWeek[6]); // Saturday
        Assert.True(cron.DaysOfWeek[0]); // Sunday mapped from 7
        Assert.False(cron.DaysOfWeek[1]); // Monday
    }
}
