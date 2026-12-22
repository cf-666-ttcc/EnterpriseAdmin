using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed class AgentGuardrailService(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    IAuthorizationScopeService authScope,
    TimeProvider clock)
{
    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private static readonly HashSet<string> ValidPhases = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentGuardrailPhases.PreModelCall,
        AgentGuardrailPhases.PostModelCall,
        AgentGuardrailPhases.PreToolCall,
        AgentGuardrailPhases.PostToolCall
    };

    private static readonly HashSet<string> ValidVerdicts = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentGuardrailVerdicts.AutoApprove,
        AgentGuardrailVerdicts.RequireApproval,
        AgentGuardrailVerdicts.Deny,
        AgentGuardrailVerdicts.Redact
    };

    private static readonly HashSet<string> ValidEnforcementModes = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentGuardrailEnforcementModes.Enforce,
        AgentGuardrailEnforcementModes.AuditOnly
    };

    private static readonly HashSet<string> ValidAssertionOperators = new(StringComparer.OrdinalIgnoreCase)
    {
        "==", "!=", ">", ">=", "<", "<=", "contains", "not_contains", "regex", "exists", "empty"
    };

    public async Task EnsureBuiltInRulesSeededAsync(CancellationToken ct)
    {
        var existingRules = await db.AgentGuardrailRules
            .ToListAsync(ct);
        var existingByName = existingRules.ToDictionary(r => r.Name, StringComparer.OrdinalIgnoreCase);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var changed = false;

        foreach (var seed in BuildBuiltInSeeds(nowUtc))
        {
            if (!existingByName.TryGetValue(seed.Name, out var existing))
            {
                db.AgentGuardrailRules.Add(seed);
                changed = true;
            }
            else if (existing.IsBuiltIn && RepairLegacyBuiltInCacheRuleConditionIfNeeded(existing, seed, nowUtc))
            {
                changed = true;
            }
        }

        if (changed)
        {
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    private static bool RepairLegacyBuiltInCacheRuleConditionIfNeeded(
        AgentGuardrailRuleRecord existing,
        AgentGuardrailRuleRecord seed,
        DateTime nowUtc)
    {
        if (!string.Equals(existing.ToolNamePattern, "evict_cache_target", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (!existing.ConditionJson.Contains("\"path\":\"region\"", StringComparison.Ordinal)
            && !existing.ConditionJson.Contains("\"path\":\"cacheKey\"", StringComparison.Ordinal))
        {
            return false;
        }

        existing.ConditionJson = seed.ConditionJson;
        existing.MessageTemplate = seed.MessageTemplate;
        existing.Description = seed.Description;
        existing.UpdatedAtUtc = nowUtc;
        existing.RowVersion = Guid.NewGuid();
        return true;
    }

    public async Task<IReadOnlyList<AgentGuardrailRuleDto>> ListRulesAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureBuiltInRulesSeededAsync(ct);

        var rows = await db.AgentGuardrailRules.AsNoTracking()
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);

        return rows.Select(MapRuleDto).ToList();
    }

    public async Task<AgentGuardrailRuleDto> CreateRuleAsync(
        Guid userId,
        CreateAgentGuardrailRuleRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInRulesSeededAsync(ct);

        var name = request.Name.Trim();
        var exists = await db.AgentGuardrailRules.AsNoTracking()
            .AnyAsync(r => r.Name == name, ct);
        if (exists)
        {
            throw ApiException.Conflict("AGENT_GUARDRAIL_NAME_EXISTS", $"已存在名为“{name}”的策略护栏规则");
        }

        var (phase, verdict, mode, condition) = ValidateRuleSpec(
            request.Phase,
            request.Verdict,
            request.EnforcementMode,
            request.Condition);

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var entity = new AgentGuardrailRuleRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Name = name,
            Description = request.Description.Trim(),
            Phase = phase,
            TargetAgentSlug = NormalizeNullableFilter(request.TargetAgentSlug),
            ToolNamePattern = NormalizeNullableFilter(request.ToolNamePattern),
            ConditionJson = JsonSerializer.Serialize(condition, StorageJsonOptions),
            Verdict = verdict,
            EnforcementMode = mode,
            MessageTemplate = string.IsNullOrWhiteSpace(request.MessageTemplate) ? null : request.MessageTemplate.Trim(),
            Priority = Math.Clamp(request.Priority, 1, 10000),
            IsBuiltIn = false,
            IsEnabled = request.IsEnabled,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };

        db.AgentGuardrailRules.Add(entity);

        await db.SaveChangesAsync(ct);
        return MapRuleDto(entity);
    }

    public async Task<AgentGuardrailRuleDto> UpdateRuleAsync(
        Guid userId,
        Guid id,
        UpdateAgentGuardrailRuleRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureBuiltInRulesSeededAsync(ct);

        var entity = await db.AgentGuardrailRules.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_GUARDRAIL_NOT_FOUND", "策略护栏规则不存在");

        entity.CheckVersion(request.RowVersion);

        var name = request.Name.Trim();
        var duplicate = await db.AgentGuardrailRules.AsNoTracking()
            .AnyAsync(r => r.Id != id && r.Name == name, ct);
        if (duplicate)
        {
            throw ApiException.Conflict("AGENT_GUARDRAIL_NAME_EXISTS", $"已存在名为“{name}”的策略护栏规则");
        }

        var (phase, verdict, mode, condition) = ValidateRuleSpec(
            request.Phase,
            request.Verdict,
            request.EnforcementMode,
            request.Condition);

        entity.Name = name;
        entity.Description = request.Description.Trim();
        entity.Phase = phase;
        entity.TargetAgentSlug = NormalizeNullableFilter(request.TargetAgentSlug);
        entity.ToolNamePattern = NormalizeNullableFilter(request.ToolNamePattern);
        entity.ConditionJson = JsonSerializer.Serialize(condition, StorageJsonOptions);
        entity.Verdict = verdict;
        entity.EnforcementMode = mode;
        entity.MessageTemplate = string.IsNullOrWhiteSpace(request.MessageTemplate) ? null : request.MessageTemplate.Trim();
        entity.Priority = Math.Clamp(request.Priority, 1, 10000);
        entity.IsEnabled = request.IsEnabled;
        entity.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        entity.RowVersion = Guid.NewGuid();

        await db.SaveChangesAsync(ct);
        return MapRuleDto(entity);
    }

    public async Task DeleteRuleAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentGuardrailRules.FirstOrDefaultAsync(r => r.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_GUARDRAIL_NOT_FOUND", "策略护栏规则不存在");

        if (entity.IsBuiltIn)
        {
            throw ApiException.Conflict("AGENT_GUARDRAIL_BUILTIN_PROTECTED", "系统内置策略护栏规则不可删除，可将其停用或切换为影子审计（AuditOnly）模式");
        }

        db.AgentGuardrailRules.Remove(entity);

        await db.SaveChangesAsync(ct);
    }

    public async Task<IReadOnlyList<AgentGuardrailLogDto>> ListLogsAsync(
        Guid userId,
        string? phase,
        string? verdict,
        int limit,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);

        var query = db.AgentGuardrailLogs.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(phase))
        {
            query = query.Where(l => l.Phase == phase.Trim());
        }

        if (!string.IsNullOrWhiteSpace(verdict))
        {
            query = query.Where(l => l.Verdict == verdict.Trim());
        }

        var rows = await query
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.Id)
            .Take(Math.Clamp(limit, 1, 200))
            .ToListAsync(ct);

        return rows.Select(l => new AgentGuardrailLogDto(
            l.Id,
            l.RuleId,
            l.RuleNameSnapshot,
            l.Phase,
            l.Verdict,
            l.EnforcementMode,
            l.WasEnforced,
            l.UserId,
            l.UserDisplayName,
            l.SessionId,
            l.AgentName,
            l.ToolName,
            l.MatchedDetail,
            l.TraceId,
            l.CreatedAtUtc)).ToList();
    }

    public async Task<EvaluateAgentGuardrailResponseDto> EvaluateDryRunAsync(
        Guid userId,
        EvaluateAgentGuardrailRequest request,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureBuiltInRulesSeededAsync(ct);

        var phase = NormalizeEnumValue(request.Phase, ValidPhases, "phase");
        var agentSlug = string.IsNullOrWhiteSpace(request.AgentSlug) ? AgentsModule.OpsTroubleshooterAgentName : request.AgentSlug.Trim();
        var enabledRules = await db.AgentGuardrailRules.AsNoTracking()
            .Where(r => r.IsEnabled && r.Phase == phase)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);

        Dictionary<string, object?>? parsedArgs = null;
        if (!string.IsNullOrWhiteSpace(request.ArgumentsJson))
        {
            try
            {
                using var doc = JsonDocument.Parse(request.ArgumentsJson);
                if (doc.RootElement.ValueKind == JsonValueKind.Object)
                {
                    parsedArgs = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
                    foreach (var p in doc.RootElement.EnumerateObject())
                    {
                        parsedArgs[p.Name] = p.Value.Clone();
                    }
                }
            }
            catch (JsonException ex)
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"测试参数 JSON 格式无效：{ex.Message}");
            }
        }

        foreach (var row in enabledRules)
        {
            var spec = ToRuleSpec(row);
            if (!EnterpriseGuardrailEvaluator.IsAgentMatch(spec.TargetAgentSlug, agentSlug))
            {
                continue;
            }

            if ((phase == AgentGuardrailPhases.PreToolCall || !string.IsNullOrWhiteSpace(spec.ToolNamePattern))
                && !EnterpriseGuardrailEvaluator.IsWildcardMatch(spec.ToolNamePattern, request.ToolName ?? string.Empty))
            {
                continue;
            }

            var textPayload = phase == AgentGuardrailPhases.PreToolCall
                ? (request.ArgumentsJson ?? "{}")
                : (request.Text ?? request.ArgumentsJson ?? string.Empty);

            if (!EnterpriseGuardrailEvaluator.TryEvaluateCondition(spec.Condition, textPayload, parsedArgs, out var detail))
            {
                continue;
            }

            var wouldEnforce = string.Equals(spec.EnforcementMode, AgentGuardrailEnforcementModes.Enforce, StringComparison.OrdinalIgnoreCase);
            var message = string.IsNullOrWhiteSpace(spec.MessageTemplate)
                ? $"命中策略护栏「{spec.Name}」（{detail}）"
                : spec.MessageTemplate;

            return new EvaluateAgentGuardrailResponseDto(
                Matched: true,
                MatchedRuleId: spec.Id,
                MatchedRuleName: spec.Name,
                Verdict: spec.Verdict,
                EnforcementMode: spec.EnforcementMode,
                WouldEnforce: wouldEnforce,
                Message: message,
                MatchedDetail: detail);
        }

        return new EvaluateAgentGuardrailResponseDto(
            Matched: false,
            MatchedRuleId: null,
            MatchedRuleName: null,
            Verdict: null,
            EnforcementMode: null,
            WouldEnforce: false,
            Message: "未命中任何启用中的策略护栏规则",
            MatchedDetail: null);
    }

    public async Task<EnterpriseGuardrailEvaluator> BuildEvaluatorForAgentAsync(
        string agentSlug,
        Guid? userId,
        string? userDisplayName,
        Guid? sessionId,
        string traceId,
        CancellationToken ct)
    {
        await EnsureBuiltInRulesSeededAsync(ct);

        var rows = await db.AgentGuardrailRules.AsNoTracking()
            .Where(r => r.IsEnabled)
            .OrderBy(r => r.Priority)
            .ThenBy(r => r.Name)
            .ToListAsync(ct);

        var specs = rows.Select(ToRuleSpec).ToList();
        return new EnterpriseGuardrailEvaluator(
            agentSlug,
            specs,
            async (hit, innerCt) =>
            {
                using var scope = scopeFactory.CreateScope();
                var scopedDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var nowUtc = clock.GetUtcNow().UtcDateTime;
                scopedDb.AgentGuardrailLogs.Add(new AgentGuardrailLogRecord
                {
                    Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
                    RuleId = hit.RuleId,
                    RuleNameSnapshot = hit.RuleName,
                    Phase = hit.Phase,
                    Verdict = hit.Verdict,
                    EnforcementMode = hit.EnforcementMode,
                    WasEnforced = hit.WasEnforced,
                    UserId = userId,
                    UserDisplayName = userDisplayName,
                    SessionId = sessionId,
                    AgentName = hit.AgentName,
                    ToolName = hit.ToolName,
                    MatchedDetail = hit.MatchedDetail.Length > 1000 ? hit.MatchedDetail[..1000] : hit.MatchedDetail,
                    TraceId = traceId,
                    CreatedAtUtc = nowUtc
                });
                await scopedDb.SaveChangesAsync(innerCt);
            });
    }

    private static (string Phase, string Verdict, string Mode, AgentGuardrailConditionDto Condition) ValidateRuleSpec(
        string rawPhase,
        string rawVerdict,
        string rawMode,
        AgentGuardrailConditionDto? rawCondition)
    {
        var phase = NormalizeEnumValue(rawPhase, ValidPhases, "phase");
        var verdict = NormalizeEnumValue(rawVerdict, ValidVerdicts, "verdict");
        var mode = NormalizeEnumValue(rawMode, ValidEnforcementModes, "enforcementMode");

        if (verdict is AgentGuardrailVerdicts.AutoApprove or AgentGuardrailVerdicts.RequireApproval
            && phase != AgentGuardrailPhases.PreToolCall)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "AutoApprove 与 RequireApproval 处置动作仅适用于 PreToolCall（工具调用前）切面");
        }

        var cond = rawCondition ?? new AgentGuardrailConditionDto();
        var matchMode = string.Equals(cond.MatchMode, "any", StringComparison.OrdinalIgnoreCase) ? "any" : "all";

        if (!string.IsNullOrWhiteSpace(cond.TextRegex))
        {
            ValidateRegexPattern(cond.TextRegex, "condition.textRegex");
        }

        var normalizedKeywords = (cond.Keywords ?? [])
            .Select(k => k?.Trim() ?? string.Empty)
            .Where(k => !string.IsNullOrWhiteSpace(k))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        var normalizedAssertions = new List<AgentGuardrailArgumentAssertionDto>();
        foreach (var a in cond.ArgumentAssertions ?? [])
        {
            if (string.IsNullOrWhiteSpace(a.Path))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "参数断言的字段路径（path）不能为空");
            }

            if (!ValidAssertionOperators.Contains(a.Operator.Trim()))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"不支持的参数比较算子：{a.Operator}");
            }

            if (string.Equals(a.Operator.Trim(), "regex", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(a.Value))
            {
                ValidateRegexPattern(a.Value, "condition.argumentAssertions.value");
            }

            normalizedAssertions.Add(new AgentGuardrailArgumentAssertionDto(
                a.Path.Trim(),
                a.Operator.Trim().ToLowerInvariant(),
                a.Value));
        }

        return (phase, verdict, mode, new AgentGuardrailConditionDto(matchMode, cond.TextRegex?.Trim(), normalizedKeywords, normalizedAssertions));
    }

    private static void ValidateRegexPattern(string pattern, string field)
    {
        try
        {
            _ = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(250));
        }
        catch (ArgumentException ex)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", $"正则表达式无效：{ex.Message}",
                new Dictionary<string, string[]> { [field] = [ex.Message] });
        }
    }

    private static string NormalizeEnumValue(string raw, HashSet<string> allowed, string fieldName)
    {
        var trimmed = raw?.Trim() ?? string.Empty;
        foreach (var candidate in allowed)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        throw ApiException.BadRequest("VALIDATION_ERROR", $"无效的 {fieldName} 取值：{raw}");
    }

    private static string? NormalizeNullableFilter(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw) || raw.Trim() == "*")
        {
            return null;
        }

        return raw.Trim();
    }

    private static GuardrailRuleSpec ToRuleSpec(AgentGuardrailRuleRecord r)
    {
        var cond = DeserializeCondition(r.ConditionJson);
        return new GuardrailRuleSpec(
            Id: r.Id,
            Name: r.Name,
            Phase: r.Phase,
            TargetAgentSlug: r.TargetAgentSlug,
            ToolNamePattern: r.ToolNamePattern,
            Condition: new GuardrailConditionSpec(
                MatchMode: cond.MatchMode,
                TextRegex: cond.TextRegex,
                Keywords: cond.Keywords ?? [],
                ArgumentAssertions: (cond.ArgumentAssertions ?? [])
                    .Select(a => new GuardrailArgumentAssertionSpec(a.Path, a.Operator, a.Value))
                    .ToList()),
            Verdict: r.Verdict,
            EnforcementMode: r.EnforcementMode,
            MessageTemplate: r.MessageTemplate,
            Priority: r.Priority);
    }

    private static AgentGuardrailRuleDto MapRuleDto(AgentGuardrailRuleRecord r) => new(
        r.Id,
        r.Name,
        r.Description,
        r.Phase,
        r.TargetAgentSlug,
        r.ToolNamePattern,
        DeserializeCondition(r.ConditionJson),
        r.Verdict,
        r.EnforcementMode,
        r.MessageTemplate,
        r.Priority,
        r.IsBuiltIn,
        r.IsEnabled,
        r.CreatedAtUtc,
        r.UpdatedAtUtc,
        r.RowVersion.ToString("D"));

    private static AgentGuardrailConditionDto DeserializeCondition(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new AgentGuardrailConditionDto();
        }

        return JsonSerializer.Deserialize<AgentGuardrailConditionDto>(json, StorageJsonOptions)
            ?? new AgentGuardrailConditionDto();
    }

    private static IReadOnlyList<AgentGuardrailRuleRecord> BuildBuiltInSeeds(DateTime utcNow) =>
    [
        new AgentGuardrailRuleRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(utcNow, TimeSpan.Zero)),
            Name = "高危数据库 DDL 破坏语句硬阻断",
            Description = "在调用大模型前拦截包含显式删库或清空核心业务表的高危 DDL 指令。",
            Phase = AgentGuardrailPhases.PreModelCall,
            TargetAgentSlug = null,
            ToolNamePattern = null,
            ConditionJson = JsonSerializer.Serialize(
                new AgentGuardrailConditionDto(
                    MatchMode: "any",
                    TextRegex: "(?i)(drop\\s+database\\s+enterprise_admin|truncate\\s+table\\s+(users|roles|audit_events|log_operations|log_access|log_auth))",
                    Keywords: [],
                    ArgumentAssertions: []),
                StorageJsonOptions),
            Verdict = AgentGuardrailVerdicts.Deny,
            EnforcementMode = AgentGuardrailEnforcementModes.Enforce,
            MessageTemplate = "检测到高危数据库 DDL 破坏语句，请求已被动态策略护栏阻断。",
            Priority = 10,
            IsBuiltIn = true,
            IsEnabled = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            RowVersion = Guid.NewGuid()
        },
        new AgentGuardrailRuleRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(utcNow, TimeSpan.Zero)),
            Name = "认证会话缓存分区保护（禁止清理 auth 分区）",
            Description = "禁止智能体通过缓存清理工具清空核心认证会话（auth）缓存分区，防止引发大规模在线会话闪断。",
            Phase = AgentGuardrailPhases.PreToolCall,
            TargetAgentSlug = null,
            ToolNamePattern = "evict_cache_target",
            ConditionJson = JsonSerializer.Serialize(
                new AgentGuardrailConditionDto(
                    MatchMode: "all",
                    TextRegex: null,
                    Keywords: [],
                    ArgumentAssertions:
                    [
                        new AgentGuardrailArgumentAssertionDto("regionKey", "==", "auth")
                    ]),
                StorageJsonOptions),
            Verdict = AgentGuardrailVerdicts.Deny,
            EnforcementMode = AgentGuardrailEnforcementModes.Enforce,
            MessageTemplate = "核心认证缓存分区（regionKey=auth）受动态策略护栏保护，禁止通过 AI 工具直接清理。",
            Priority = 20,
            IsBuiltIn = true,
            IsEnabled = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            RowVersion = Guid.NewGuid()
        },
        new AgentGuardrailRuleRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(utcNow, TimeSpan.Zero)),
            Name = "非核心单缓存键清理自动放行（默认影子审计）",
            Description = "结合官方 UseToolApproval 参数级规则：当仅清理单个指定 targetId 且非 auth 分区时可免弹窗放行（默认处于 AuditOnly 影子观察模式，确认无误后可切换为 Enforce）。",
            Phase = AgentGuardrailPhases.PreToolCall,
            TargetAgentSlug = null,
            ToolNamePattern = "evict_cache_target",
            ConditionJson = JsonSerializer.Serialize(
                new AgentGuardrailConditionDto(
                    MatchMode: "all",
                    TextRegex: null,
                    Keywords: [],
                    ArgumentAssertions:
                    [
                        new AgentGuardrailArgumentAssertionDto("targetId", "exists", null),
                        new AgentGuardrailArgumentAssertionDto("regionKey", "!=", "auth")
                    ]),
                StorageJsonOptions),
            Verdict = AgentGuardrailVerdicts.AutoApprove,
            EnforcementMode = AgentGuardrailEnforcementModes.AuditOnly,
            MessageTemplate = "满足低风险单缓存键清理阈值，自动审批放行。",
            Priority = 50,
            IsBuiltIn = true,
            IsEnabled = true,
            CreatedAtUtc = utcNow,
            UpdatedAtUtc = utcNow,
            RowVersion = Guid.NewGuid()
        }
    ];
}
