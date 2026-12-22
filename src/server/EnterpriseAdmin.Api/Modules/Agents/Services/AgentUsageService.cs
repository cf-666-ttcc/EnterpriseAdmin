using System.Globalization;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.System.Contracts;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed record AgentTokenBudgetStatus(
    bool IsExceeded,
    long TodayUserTokensUsed,
    long DailyUserTokenBudget,
    long TodayGlobalTokensUsed,
    long DailyGlobalTokenBudget,
    string? Reason);

public sealed class AgentUsageService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    TimeProvider clock,
    ISystemSettingsReader? settings = null,
    IOptionsMonitor<AgentProviderOptions>? optionsMonitor = null)
{
    public async Task<(long DailyUserBudget, long DailyGlobalBudget)> ResolveDailyBudgetsAsync(CancellationToken ct)
    {
        var userBudget = Math.Max(0L, optionsMonitor?.CurrentValue.DailyUserTokenBudget ?? 0L);
        var globalBudget = Math.Max(0L, optionsMonitor?.CurrentValue.DailyGlobalTokenBudget ?? 0L);

        if (settings is not null)
        {
            var rawUser = await settings.TryGetValueAsync(AgentsModule.SettingDailyUserTokenBudget, ct);
            if (long.TryParse(rawUser, CultureInfo.InvariantCulture, out var parsedUser) && parsedUser >= 0)
            {
                userBudget = parsedUser;
            }

            var rawGlobal = await settings.TryGetValueAsync(AgentsModule.SettingDailyGlobalTokenBudget, ct);
            if (long.TryParse(rawGlobal, CultureInfo.InvariantCulture, out var parsedGlobal) && parsedGlobal >= 0)
            {
                globalBudget = parsedGlobal;
            }
        }

        return (userBudget, globalBudget);
    }

    public async Task<AgentTokenBudgetStatus> CheckBudgetStatusAsync(Guid? userId, CancellationToken ct)
    {
        var (userBudget, globalBudget) = await ResolveDailyBudgetsAsync(ct);
        var todayUtc = clock.GetUtcNow().UtcDateTime.Date;

        var todayUserTokens = userId.HasValue
            ? await SumMessageTokensAsync(todayUtc, userId.Value, ct)
                + await SumWorkflowTokensAsync(todayUtc, userId.Value, ct)
            : 0L;
        var todayGlobalTokens = await SumMessageTokensAsync(todayUtc, ownerUserId: null, ct)
            + await SumWorkflowTokensAsync(todayUtc, ownerUserId: null, ct)
            + await SumDiagnosisTokensAsync(todayUtc, ct)
            + await SumDigestTokensAsync(todayUtc, ct);

        if (globalBudget > 0 && todayGlobalTokens >= globalBudget)
        {
            return new AgentTokenBudgetStatus(
                IsExceeded: true,
                TodayUserTokensUsed: todayUserTokens,
                DailyUserTokenBudget: userBudget,
                TodayGlobalTokensUsed: todayGlobalTokens,
                DailyGlobalTokenBudget: globalBudget,
                Reason: $"已达到全平台每日 Token 预算上限（{todayGlobalTokens:N0} / {globalBudget:N0}）");
        }

        if (userId.HasValue && userBudget > 0 && todayUserTokens >= userBudget)
        {
            return new AgentTokenBudgetStatus(
                IsExceeded: true,
                TodayUserTokensUsed: todayUserTokens,
                DailyUserTokenBudget: userBudget,
                TodayGlobalTokensUsed: todayGlobalTokens,
                DailyGlobalTokenBudget: globalBudget,
                Reason: $"已达到本人每日 Token 预算上限（{todayUserTokens:N0} / {userBudget:N0}）");
        }

        return new AgentTokenBudgetStatus(
            IsExceeded: false,
            TodayUserTokensUsed: todayUserTokens,
            DailyUserTokenBudget: userBudget,
            TodayGlobalTokensUsed: todayGlobalTokens,
            DailyGlobalTokenBudget: globalBudget,
            Reason: null);
    }

    public async Task EnsureWithinBudgetAsync(Guid? userId, CancellationToken ct)
    {
        var status = await CheckBudgetStatusAsync(userId, ct);
        if (status.IsExceeded)
        {
            throw new ApiException(
                StatusCodes.Status429TooManyRequests,
                "AGENT_TOKEN_BUDGET_EXCEEDED",
                status.Reason ?? "已超出每日 Token 预算配额，请次日 (UTC) 再试或联系管理员调整预算");
        }
    }

    private async Task<long> SumMessageTokensAsync(DateTime startUtc, Guid? ownerUserId, CancellationToken ct)
    {
        var query = db.AgentMessages.AsNoTracking()
            .Where(m => m.Role == "assistant" && m.CreatedAtUtc >= startUtc);
        if (ownerUserId.HasValue)
        {
            query = query.Where(m => m.OwnerUserId == ownerUserId.Value);
        }

        return await query
            .SumAsync(m => (m.InputTokens ?? 0L) + (m.OutputTokens ?? 0L), ct);
    }

    private async Task<long> SumWorkflowTokensAsync(DateTime startUtc, Guid? ownerUserId, CancellationToken ct)
    {
        var query = db.AgentWorkflowRuns.AsNoTracking()
            .Where(r => r.CreatedAtUtc >= startUtc);
        if (ownerUserId.HasValue)
        {
            query = query.Where(r => r.UserId == ownerUserId.Value);
        }

        return await query
            .SumAsync(r => (r.TotalInputTokens ?? 0L) + (r.TotalOutputTokens ?? 0L), ct);
    }

    private async Task<long> SumDiagnosisTokensAsync(DateTime startUtc, CancellationToken ct) =>
        await db.AgentAlertDiagnoses.AsNoTracking()
            .Where(d => d.Status == AgentAlertDiagnosisStatus.Succeeded && d.CreatedAtUtc >= startUtc)
            .SumAsync(d => (d.InputTokens ?? 0L) + (d.OutputTokens ?? 0L), ct);

    private async Task<long> SumDigestTokensAsync(DateTime startUtc, CancellationToken ct) =>
        await db.AgentOpsDigests.AsNoTracking()
            .Where(d => d.Status == AgentOpsDigestStatus.Succeeded && d.CreatedAtUtc >= startUtc)
            .SumAsync(d => (d.InputTokens ?? 0L) + (d.OutputTokens ?? 0L), ct);

    public async Task<AgentUsageSummaryDto> GetUsageSummaryAsync(
        Guid userId,
        int days,
        string? scope,
        CancellationToken ct)
    {
        var normalizedScope = string.Equals(scope?.Trim(), "all", StringComparison.OrdinalIgnoreCase)
            ? "all"
            : "mine";

        if (normalizedScope == "all")
        {
            await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        }
        else
        {
            await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        }

        var clampedDays = Math.Clamp(days, 1, 90);
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var startDateUtc = nowUtc.Date.AddDays(-(clampedDays - 1));

        var sessionQuery = db.AgentSessions.AsNoTracking()
            .Where(s => s.CreatedAtUtc >= startDateUtc);
        var messageQuery = db.AgentMessages.AsNoTracking()
            .Where(m => m.Role == "assistant" && m.CreatedAtUtc >= startDateUtc);

        if (normalizedScope == "mine")
        {
            sessionQuery = sessionQuery.Where(s => s.OwnerUserId == userId);
            messageQuery = messageQuery.Where(m => m.OwnerUserId == userId);
        }

        var totalSessions = await sessionQuery.CountAsync(ct);

        var chatByProviderModel = await (
            from msg in messageQuery
            join sess in db.AgentSessions.AsNoTracking() on msg.SessionId equals sess.Id
            let providerName = msg.ProviderNameSnapshot ?? sess.ProviderNameSnapshot ?? sess.ProviderTypeSnapshot ?? sess.ProviderSource
            let modelName = msg.ModelSnapshot ?? sess.ModelSnapshot ?? "unknown"
            group msg by new { ProviderName = providerName, Model = modelName } into g
            select new
            {
                g.Key.ProviderName,
                g.Key.Model,
                Runs = g.Count(),
                InputTokens = g.Sum(x => x.InputTokens ?? 0L),
                OutputTokens = g.Sum(x => x.OutputTokens ?? 0L)
            }).ToListAsync(ct);

        var chatByDay = await messageQuery
            .GroupBy(m => m.CreatedAtUtc.Date)
            .Select(g => new
            {
                Day = g.Key,
                Runs = g.Count(),
                InputTokens = g.Sum(x => x.InputTokens ?? 0L),
                OutputTokens = g.Sum(x => x.OutputTokens ?? 0L)
            })
            .ToListAsync(ct);

        var diagnosisByProviderModel = normalizedScope == "all"
            ? await db.AgentAlertDiagnoses.AsNoTracking()
                .Where(d => d.CreatedAtUtc >= startDateUtc && d.Status == AgentAlertDiagnosisStatus.Succeeded)
                .GroupBy(d => new
                {
                    ProviderName = d.ProviderNameSnapshot ?? "default",
                    Model = d.ModelSnapshot ?? "unknown"
                })
                .Select(g => new
                {
                    g.Key.ProviderName,
                    g.Key.Model,
                    Runs = g.Count(),
                    InputTokens = g.Sum(x => x.InputTokens ?? 0L),
                    OutputTokens = g.Sum(x => x.OutputTokens ?? 0L)
                })
                .ToListAsync(ct)
            : [];

        var diagnosisByDay = normalizedScope == "all"
            ? await db.AgentAlertDiagnoses.AsNoTracking()
                .Where(d => d.CreatedAtUtc >= startDateUtc && d.Status == AgentAlertDiagnosisStatus.Succeeded)
                .GroupBy(d => d.CreatedAtUtc.Date)
                .Select(g => new
                {
                    Day = g.Key,
                    Runs = g.Count(),
                    InputTokens = g.Sum(x => x.InputTokens ?? 0L),
                    OutputTokens = g.Sum(x => x.OutputTokens ?? 0L)
                })
                .ToListAsync(ct)
            : [];

        var digestByProviderModel = normalizedScope == "all"
            ? await db.AgentOpsDigests.AsNoTracking()
                .Where(d => d.CreatedAtUtc >= startDateUtc && d.Status == AgentOpsDigestStatus.Succeeded)
                .GroupBy(d => new
                {
                    ProviderName = d.ProviderNameSnapshot ?? "default",
                    Model = d.ModelSnapshot ?? "unknown"
                })
                .Select(g => new
                {
                    g.Key.ProviderName,
                    g.Key.Model,
                    Runs = g.Count(),
                    InputTokens = g.Sum(x => x.InputTokens ?? 0L),
                    OutputTokens = g.Sum(x => x.OutputTokens ?? 0L)
                })
                .ToListAsync(ct)
            : [];

        var digestByDay = normalizedScope == "all"
            ? await db.AgentOpsDigests.AsNoTracking()
                .Where(d => d.CreatedAtUtc >= startDateUtc && d.Status == AgentOpsDigestStatus.Succeeded)
                .GroupBy(d => d.CreatedAtUtc.Date)
                .Select(g => new
                {
                    Day = g.Key,
                    Runs = g.Count(),
                    InputTokens = g.Sum(x => x.InputTokens ?? 0L),
                    OutputTokens = g.Sum(x => x.OutputTokens ?? 0L)
                })
                .ToListAsync(ct)
            : [];

        var workflowQuery = db.AgentWorkflowRuns.AsNoTracking()
            .Where(w => w.CreatedAtUtc >= startDateUtc
                && (w.TotalInputTokens > 0 || w.TotalOutputTokens > 0 || w.Status == AgentBackgroundRunStatuses.Completed));
        if (normalizedScope == "mine")
        {
            workflowQuery = workflowQuery.Where(w => w.UserId == userId);
        }

        var workflowByProviderModel = await workflowQuery
            .GroupBy(w => new
            {
                ProviderName = w.ProviderNameSnapshot ?? "default",
                Model = w.ModelSnapshot ?? "unknown"
            })
            .Select(g => new
            {
                g.Key.ProviderName,
                g.Key.Model,
                Runs = g.Count(),
                InputTokens = g.Sum(x => x.TotalInputTokens ?? 0L),
                OutputTokens = g.Sum(x => x.TotalOutputTokens ?? 0L)
            })
            .ToListAsync(ct);

        var workflowByDay = await workflowQuery
            .GroupBy(w => w.CreatedAtUtc.Date)
            .Select(g => new
            {
                Day = g.Key,
                Runs = g.Count(),
                InputTokens = g.Sum(x => x.TotalInputTokens ?? 0L),
                OutputTokens = g.Sum(x => x.TotalOutputTokens ?? 0L)
            })
            .ToListAsync(ct);

        var breakdownMap = new Dictionary<(string Provider, string Model), (int Runs, long Input, long Output)>();
        var dailyMap = new Dictionary<DateTime, (int Runs, long Input, long Output)>();

        void AccumulateProvider(string providerName, string model, int runs, long inTok, long outTok)
        {
            var pmKey = (providerName, model);
            breakdownMap.TryGetValue(pmKey, out var pmCur);
            breakdownMap[pmKey] = (pmCur.Runs + runs, pmCur.Input + inTok, pmCur.Output + outTok);
        }

        void AccumulateDay(DateTime dayKey, int runs, long inTok, long outTok)
        {
            dailyMap.TryGetValue(dayKey, out var dCur);
            dailyMap[dayKey] = (dCur.Runs + runs, dCur.Input + inTok, dCur.Output + outTok);
        }

        foreach (var g in chatByProviderModel) AccumulateProvider(g.ProviderName, g.Model, g.Runs, g.InputTokens, g.OutputTokens);
        foreach (var g in diagnosisByProviderModel) AccumulateProvider(g.ProviderName, g.Model, g.Runs, g.InputTokens, g.OutputTokens);
        foreach (var g in digestByProviderModel) AccumulateProvider(g.ProviderName, g.Model, g.Runs, g.InputTokens, g.OutputTokens);
        foreach (var g in workflowByProviderModel) AccumulateProvider(g.ProviderName, g.Model, g.Runs, g.InputTokens, g.OutputTokens);

        foreach (var d in chatByDay) AccumulateDay(d.Day, d.Runs, d.InputTokens, d.OutputTokens);
        foreach (var d in diagnosisByDay) AccumulateDay(d.Day, d.Runs, d.InputTokens, d.OutputTokens);
        foreach (var d in digestByDay) AccumulateDay(d.Day, d.Runs, d.InputTokens, d.OutputTokens);
        foreach (var d in workflowByDay) AccumulateDay(d.Day, d.Runs, d.InputTokens, d.OutputTokens);

        var totalChatRuns = chatByProviderModel.Sum(x => x.Runs) + workflowByProviderModel.Sum(x => x.Runs);
        var totalDiagnosisRuns = diagnosisByProviderModel.Sum(x => x.Runs) + digestByProviderModel.Sum(x => x.Runs);

        var feedbackQuery = db.AgentMessageFeedbacks.AsNoTracking()
            .Where(f => f.CreatedAtUtc >= startDateUtc);
        if (normalizedScope == "mine")
        {
            feedbackQuery = feedbackQuery.Where(f => f.UserId == userId);
        }

        var feedbackRows = await feedbackQuery
            .GroupBy(f => new
            {
                ProviderName = f.ProviderNameSnapshot ?? "default",
                Model = f.ModelSnapshot ?? "unknown",
                f.Rating
            })
            .Select(g => new
            {
                g.Key.ProviderName,
                g.Key.Model,
                g.Key.Rating,
                Count = g.Count()
            })
            .ToListAsync(ct);

        var feedbackByPm = new Dictionary<(string Provider, string Model), (int Positive, int Negative)>();
        foreach (var fb in feedbackRows)
        {
            var key = (fb.ProviderName, fb.Model);
            feedbackByPm.TryGetValue(key, out var cur);
            if (string.Equals(fb.Rating, AgentMessageFeedbackRatings.Positive, StringComparison.OrdinalIgnoreCase))
            {
                feedbackByPm[key] = (cur.Positive + fb.Count, cur.Negative);
            }
            else if (string.Equals(fb.Rating, AgentMessageFeedbackRatings.Negative, StringComparison.OrdinalIgnoreCase))
            {
                feedbackByPm[key] = (cur.Positive, cur.Negative + fb.Count);
            }
        }

        var byProviderModel = breakdownMap
            .Select(kv =>
            {
                feedbackByPm.TryGetValue(kv.Key, out var fbStat);
                return new AgentUsageProviderBreakdownDto(
                    ProviderName: kv.Key.Provider,
                    Model: kv.Key.Model,
                    Runs: kv.Value.Runs,
                    InputTokens: kv.Value.Input,
                    OutputTokens: kv.Value.Output,
                    PositiveFeedbackCount: fbStat.Positive,
                    NegativeFeedbackCount: fbStat.Negative);
            })
            .OrderByDescending(x => x.InputTokens + x.OutputTokens)
            .ThenByDescending(x => x.Runs)
            .ToList();

        var dailySeries = new List<AgentUsageDailyPointDto>(clampedDays);
        for (var i = 0; i < clampedDays; i++)
        {
            var day = startDateUtc.AddDays(i);
            dailyMap.TryGetValue(day, out var stat);
            dailySeries.Add(new AgentUsageDailyPointDto(
                Date: day.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                Runs: stat.Runs,
                InputTokens: stat.Input,
                OutputTokens: stat.Output));
        }

        var totalInputTokens = byProviderModel.Sum(x => x.InputTokens);
        var totalOutputTokens = byProviderModel.Sum(x => x.OutputTokens);
        var budget = await CheckBudgetStatusAsync(userId, ct);

        return new AgentUsageSummaryDto(
            Days: clampedDays,
            Scope: normalizedScope,
            TotalSessions: totalSessions,
            TotalChatRuns: totalChatRuns,
            TotalDiagnosisRuns: totalDiagnosisRuns,
            TotalInputTokens: totalInputTokens,
            TotalOutputTokens: totalOutputTokens,
            TodayUserTokensUsed: budget.TodayUserTokensUsed,
            DailyUserTokenBudget: budget.DailyUserTokenBudget,
            TodayGlobalTokensUsed: budget.TodayGlobalTokensUsed,
            DailyGlobalTokenBudget: budget.DailyGlobalTokenBudget,
            ByProviderModel: byProviderModel,
            DailySeries: dailySeries);
    }
}
