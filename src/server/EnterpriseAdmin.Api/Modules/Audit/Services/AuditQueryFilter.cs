using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.Audit.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Audit.Persistence;

public sealed record AuditFilterCriteria(
    string? Action,
    string? TraceId,
    Guid? ActorId,
    string? ActorName,
    string? ResourceType,
    string? ResourceId,
    string? Outcome,
    string? ClientIp,
    DateTime? FromUtc,
    DateTime? ToUtc);

public static class AuditQueryFilter
{
    private static readonly Dictionary<string, string> AllowedOutcomes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Success"] = "Success",
        ["Failure"] = "Failure",
        ["Denied"] = "Denied"
    };

    public static (DateTime? FromUtc, DateTime? ToUtc) ValidateAndNormalizeRange(
        DateTime? fromUtc,
        DateTime? toUtc,
        DateTime utcNow,
        bool defaultLast30DaysIfEmpty = false)
    {
        DateTime? normalizedFrom = fromUtc.HasValue ? NormalizeToUtc(fromUtc.Value) : null;
        DateTime? normalizedTo = toUtc.HasValue ? NormalizeToUtc(toUtc.Value) : null;

        if (defaultLast30DaysIfEmpty && !normalizedFrom.HasValue && !normalizedTo.HasValue)
        {
            return (utcNow.AddDays(-30), utcNow);
        }

        if (normalizedFrom.HasValue && normalizedTo.HasValue)
        {
            if (normalizedFrom.Value > normalizedTo.Value)
            {
                throw ApiException.BadRequest("AUDIT_INVALID_RANGE", "开始时间不能晚于结束时间");
            }

            if ((normalizedTo.Value - normalizedFrom.Value).TotalDays > 90)
            {
                throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "审计查询时间范围不能超过 90 天");
            }
        }
        else if (normalizedFrom.HasValue && (utcNow - normalizedFrom.Value).TotalDays > 90)
        {
            throw ApiException.BadRequest("AUDIT_RANGE_TOO_LARGE", "单侧时间范围不能早于 90 天前，请同时指定结束时间");
        }

        return (normalizedFrom, normalizedTo);
    }

    public static string? ValidateOutcome(string? outcome)
    {
        if (string.IsNullOrWhiteSpace(outcome))
        {
            return null;
        }

        if (!AllowedOutcomes.TryGetValue(outcome.Trim(), out var canonical))
        {
            throw ApiException.BadRequest("AUDIT_INVALID_OUTCOME", "无效的结果状态，仅支持 Success、Failure 或 Denied");
        }

        return canonical;
    }

    public static IQueryable<AuditEvent> Apply(
        IQueryable<AuditEvent> query,
        AuditFilterCriteria filter,
        bool isRelational)
    {
        if (!string.IsNullOrWhiteSpace(filter.Action))
        {
            var rawAction = filter.Action.Trim();
            if (isRelational)
            {
                var pattern = SearchPattern.ContainsLiteral(rawAction);
                query = query.Where(a => EF.Functions.ILike(a.Action, pattern, "!"));
            }
            else
            {
                query = query.Where(a => a.Action.Contains(rawAction, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (!string.IsNullOrWhiteSpace(filter.TraceId))
        {
            var tid = filter.TraceId.Trim();
            query = query.Where(a => a.TraceId == tid);
        }

        if (filter.ActorId.HasValue)
        {
            query = query.Where(a => a.ActorId == filter.ActorId.Value);
        }

        if (!string.IsNullOrWhiteSpace(filter.ActorName))
        {
            var rawActor = filter.ActorName.Trim();
            if (isRelational)
            {
                var pattern = SearchPattern.ContainsLiteral(rawActor);
                query = query.Where(a => EF.Functions.ILike(a.ActorName, pattern, "!"));
            }
            else
            {
                query = query.Where(a => a.ActorName.Contains(rawActor, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (!string.IsNullOrWhiteSpace(filter.ResourceType))
        {
            var rt = filter.ResourceType.Trim();
            if (isRelational)
            {
                query = query.Where(a => EF.Functions.ILike(a.ResourceType, rt));
            }
            else
            {
                query = query.Where(a => string.Equals(a.ResourceType, rt, StringComparison.OrdinalIgnoreCase));
            }
        }

        if (!string.IsNullOrWhiteSpace(filter.ResourceId))
        {
            var rid = filter.ResourceId.Trim();
            query = query.Where(a => a.ResourceId == rid);
        }

        var canonicalOutcome = ValidateOutcome(filter.Outcome);
        if (canonicalOutcome is not null)
        {
            query = query.Where(a => a.Outcome == canonicalOutcome);
        }

        if (!string.IsNullOrWhiteSpace(filter.ClientIp))
        {
            var ip = filter.ClientIp.Trim();
            query = query.Where(a => a.ClientIp != null && a.ClientIp.StartsWith(ip));
        }

        if (filter.FromUtc.HasValue)
        {
            query = query.Where(a => a.CreatedAtUtc >= filter.FromUtc.Value);
        }

        if (filter.ToUtc.HasValue)
        {
            query = query.Where(a => a.CreatedAtUtc <= filter.ToUtc.Value);
        }

        return query;
    }

    public static DateTime NormalizeToUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
