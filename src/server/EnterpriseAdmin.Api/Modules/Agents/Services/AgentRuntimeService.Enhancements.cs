using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Agents.Compaction;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Agents.Suggestions;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

/// <summary>
/// Chat experience enhancements partial for <see cref="AgentRuntimeService"/>:
/// branch-aware tree projection & cursor pagination, Reload / Edit / SwitchBranch,
/// live MessageInjectingChatClient steer bridge, message feedback CRUD,
/// structured post-turn follow-up suggestions, and rich tool-payload retention.
/// </summary>
public sealed partial class AgentRuntimeService
{
    public const int DefaultSessionMessagePageSize = 50;
    private const int MaxRichToolJsonLength = 8192;

    private static readonly HashSet<string> RichPayloadToolNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "get_operational_overview",
        "get_log_health_summary",
        "list_alerts",
        "get_alert_detail",
        "search_knowledge",
        "search_knowledge_base",
        "save_memory",
        "forget_memory"
    };

    [GeneratedRegex(@"^(?<title>.+?)\s*\(Chunk\s*#\d+,\s*RRF=(?<rrf>[0-9.]+)\)\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex KnowledgeSourceMetaRegex();

    public sealed class RunInjectionBridge
    {
        private readonly Lock _gate = new();
        private MessageInjectingChatClient? _injector;
        private AgentSession? _session;
        private EnterpriseGuardrailEvaluator? _guardrails;
        private bool _closed;

        public void Attach(
            MessageInjectingChatClient? injector,
            AgentSession session,
            EnterpriseGuardrailEvaluator? guardrails)
        {
            lock (_gate)
            {
                if (_closed) return;
                _injector = injector;
                _session = session;
                _guardrails = guardrails;
            }
        }

        public void Close()
        {
            lock (_gate)
            {
                _closed = true;
                _injector = null;
                _session = null;
                _guardrails = null;
            }
        }

        public async Task<(bool Injected, int PendingCount)> TryEnqueueAsync(
            string text,
            CancellationToken ct)
        {
            MessageInjectingChatClient? injector;
            AgentSession? session;
            EnterpriseGuardrailEvaluator? guardrails;
            lock (_gate)
            {
                if (_closed || _injector is null || _session is null)
                {
                    return (false, 0);
                }

                injector = _injector;
                session = _session;
                guardrails = _guardrails;
            }

            var effectiveText = text;
            if (guardrails is not null)
            {
                var preEval = await guardrails.EvaluateTextPhaseAsync(
                    AgentGuardrailPhases.PreModelCall,
                    text,
                    toolName: null,
                    emitAuditHit: true,
                    ct);
                if (preEval.Matched && preEval.Rule is not null)
                {
                    if (string.Equals(preEval.Rule.Verdict, AgentGuardrailVerdicts.Deny, StringComparison.OrdinalIgnoreCase))
                    {
                        throw ApiException.BadRequest(
                            "AGENT_GUARDRAIL_BLOCKED",
                            string.IsNullOrWhiteSpace(preEval.Message) ? preEval.Rule.Name : preEval.Message);
                    }

                    if (string.Equals(preEval.Rule.Verdict, AgentGuardrailVerdicts.Redact, StringComparison.OrdinalIgnoreCase))
                    {
                        var mask = string.IsNullOrWhiteSpace(preEval.Rule.MessageTemplate)
                            ? "[POLICY_REDACTED]"
                            : preEval.Rule.MessageTemplate.Trim();
                        effectiveText = EnterpriseGuardrailEvaluator.ApplyTextRedaction(preEval.Rule.Condition, text, mask);
                    }
                }
            }

            await injector.EnqueueMessagesAsync(session, [new ChatMessage(ChatRole.User, effectiveText)], ct);
            var pending = await injector.GetPendingMessagesAsync(session, ct);
            return (true, pending.Count);
        }
    }

    internal sealed record ResolvedMessageTree(
        IReadOnlyList<AgentMessageRecord> ActivePath,
        IReadOnlyList<AgentBranchNodeDto> BranchNodes,
        Guid? EffectiveLeafId);

    internal static ResolvedMessageTree ResolveMessageTree(
        IReadOnlyList<AgentMessageRecord> allMessages,
        Guid? activeLeafMessageId)
    {
        if (allMessages.Count == 0)
        {
            return new ResolvedMessageTree([], [], null);
        }

        // Ordered chronologically so legacy messages (ParentMessageId == null) link cleanly
        var ordered = allMessages
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.Id)
            .ToList();

        var hasAnyExplicitParent = ordered.Any(m => m.ParentMessageId.HasValue);
        var effectiveParent = new Dictionary<Guid, Guid?>(ordered.Count);

        if (!hasAnyExplicitParent)
        {
            // Legacy linear conversation: infer sequential parent chain
            Guid? prevId = null;
            foreach (var msg in ordered)
            {
                effectiveParent[msg.Id] = prevId;
                prevId = msg.Id;
            }
        }
        else
        {
            // Mixed/tree conversation: root nodes have null parent; legacy prefix messages without ParentMessageId
            // before the first branched node link linearly unless multiple roots exist at root level.
            var byId = ordered.ToDictionary(m => m.Id);
            var childrenOf = new Dictionary<Guid, List<AgentMessageRecord>>();
            var rootMessages = new List<AgentMessageRecord>();

            foreach (var msg in ordered)
            {
                if (msg.ParentMessageId.HasValue && byId.ContainsKey(msg.ParentMessageId.Value))
                {
                    effectiveParent[msg.Id] = msg.ParentMessageId.Value;
                    if (!childrenOf.TryGetValue(msg.ParentMessageId.Value, out var list))
                    {
                        list = [];
                        childrenOf[msg.ParentMessageId.Value] = list;
                    }
                    list.Add(msg);
                }
                else
                {
                    effectiveParent[msg.Id] = null;
                    rootMessages.Add(msg);
                }
            }

            // If a legacy conversation had linear rows (all ParentMessageId == null) before branching was added later,
            // link consecutive unparented non-user/user rows that have no explicit children until the first branched row.
            if (rootMessages.Count > 1)
            {
                // Detect whether these multiple roots are an older linear sequence (alternating roles with no siblings at root)
                // vs explicit root-level edited user siblings (multiple user messages at root).
                var allRootsAreUser = rootMessages.All(r => string.Equals(r.Role, "user", StringComparison.OrdinalIgnoreCase));
                if (!allRootsAreUser)
                {
                    Guid? prevLegacyId = null;
                    foreach (var r in rootMessages)
                    {
                        effectiveParent[r.Id] = prevLegacyId;
                        prevLegacyId = r.Id;
                    }
                }
            }
        }

        var childrenMap = new Dictionary<Guid, List<AgentMessageRecord>>();
        foreach (var msg in ordered)
        {
            var pid = effectiveParent[msg.Id];
            if (pid.HasValue)
            {
                if (!childrenMap.TryGetValue(pid.Value, out var list))
                {
                    list = [];
                    childrenMap[pid.Value] = list;
                }
                list.Add(msg);
            }
        }

        var messageById = ordered.ToDictionary(m => m.Id);
        Guid leafId;
        if (activeLeafMessageId.HasValue && messageById.ContainsKey(activeLeafMessageId.Value))
        {
            leafId = FollowLatestDescendant(activeLeafMessageId.Value, childrenMap);
        }
        else
        {
            leafId = ordered[^1].Id;
        }

        var activePath = new List<AgentMessageRecord>();
        var visited = new HashSet<Guid>();
        Guid? cursor = leafId;
        while (cursor.HasValue && visited.Add(cursor.Value) && messageById.TryGetValue(cursor.Value, out var node))
        {
            activePath.Add(node);
            cursor = effectiveParent[cursor.Value];
        }
        activePath.Reverse();

        var branchNodes = ordered
            .Select(m => new AgentBranchNodeDto(
                Id: m.Id,
                ParentMessageId: effectiveParent[m.Id],
                Role: m.Role,
                CreatedAtUtc: m.CreatedAtUtc))
            .ToList();

        return new ResolvedMessageTree(activePath, branchNodes, leafId);
    }

    private static Guid FollowLatestDescendant(
        Guid startId,
        Dictionary<Guid, List<AgentMessageRecord>> childrenMap)
    {
        var current = startId;
        var guard = new HashSet<Guid> { current };
        while (childrenMap.TryGetValue(current, out var children) && children.Count > 0)
        {
            var next = children[^1].Id;
            if (!guard.Add(next))
            {
                break;
            }
            current = next;
        }
        return current;
    }

    internal static (HashSet<Guid> AncestorTurnIds, DateTime? LegacyCutoffUtc, bool SkipLegacyNullTurns) ComputeBranchHistoryScope(
        IReadOnlyList<AgentMessageRecord> allMessages,
        Guid? anchorParentMessageId)
    {
        if (allMessages.Count == 0)
        {
            return ([], null, true);
        }

        if (!anchorParentMessageId.HasValue)
        {
            // Branching from root (editing the very first user message): zero prior history
            return ([], null, true);
        }

        var tree = ResolveMessageTree(allMessages, anchorParentMessageId);
        var ancestorTurns = new HashSet<Guid>();
        DateTime? latestLegacyUtc = null;
        var hasLegacyMessageInAncestors = false;

        foreach (var msg in tree.ActivePath)
        {
            if (msg.TurnId.HasValue)
            {
                ancestorTurns.Add(msg.TurnId.Value);
            }
            else
            {
                hasLegacyMessageInAncestors = true;
                if (!latestLegacyUtc.HasValue || msg.CreatedAtUtc > latestLegacyUtc.Value)
                {
                    latestLegacyUtc = msg.CreatedAtUtc;
                }
            }
        }

        // Allow 5s tolerance for legacy history items persisted slightly after assistant message timestamp
        var cutoff = hasLegacyMessageInAncestors && latestLegacyUtc.HasValue
            ? latestLegacyUtc.Value.AddSeconds(5)
            : (DateTime?)null;

        return (ancestorTurns, cutoff, !hasLegacyMessageInAncestors);
    }

    public async Task<AgentSessionMessagesPageDto> GetSessionMessagesPageAsync(
        Guid userId,
        Guid sessionId,
        Guid? beforeMessageId,
        int limit,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);

        var session = await db.AgentSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.OwnerUserId == userId, ct)
            ?? throw ApiException.NotFound("AGENT_SESSION_NOT_FOUND", "会话不存在或无权访问");

        // Project only lightweight tree topology columns first, then hydrate full message bodies only for the target page slice.
        var topologyRows = await db.AgentMessages.AsNoTracking()
            .Where(m => m.SessionId == sessionId && m.OwnerUserId == userId)
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.Id)
            .Select(m => new AgentMessageRecord
            {
                Id = m.Id,
                ParentMessageId = m.ParentMessageId,
                TurnId = m.TurnId,
                Role = m.Role,
                CreatedAtUtc = m.CreatedAtUtc
            })
            .ToListAsync(ct);

        var tree = ResolveMessageTree(topologyRows, session.ActiveLeafMessageId);
        var path = tree.ActivePath;
        var clampedLimit = Math.Clamp(limit, 10, 200);

        var endIndex = path.Count;
        if (beforeMessageId.HasValue)
        {
            var foundIdx = -1;
            for (var i = 0; i < path.Count; i++)
            {
                if (path[i].Id == beforeMessageId.Value)
                {
                    foundIdx = i;
                    break;
                }
            }

            if (foundIdx >= 0)
            {
                endIndex = foundIdx;
            }
        }

        var startIndex = Math.Max(0, endIndex - clampedLimit);
        var pageIds = path.Skip(startIndex).Take(endIndex - startIndex).Select(m => m.Id).ToList();
        var hydratedById = pageIds.Count > 0
            ? await db.AgentMessages.AsNoTracking()
                .Where(m => m.SessionId == sessionId && m.OwnerUserId == userId && pageIds.Contains(m.Id))
                .ToDictionaryAsync(m => m.Id, ct)
            : new Dictionary<Guid, AgentMessageRecord>();
        var pageRecords = pageIds
            .Where(hydratedById.ContainsKey)
            .Select(id => hydratedById[id])
            .ToList();
        var feedbackMap = await LoadFeedbackMapAsync(userId, pageRecords.Select(m => m.Id).ToList(), ct);
        var parentLookup = tree.BranchNodes.ToDictionary(n => n.Id, n => n.ParentMessageId);

        var dtos = pageRecords
            .Select(m => MapMessageDto(m, parentLookup.GetValueOrDefault(m.Id), feedbackMap.GetValueOrDefault(m.Id)))
            .ToList();

        return new AgentSessionMessagesPageDto(
            Messages: dtos,
            HasEarlierMessages: startIndex > 0,
            OldestLoadedMessageId: pageRecords.Count > 0 ? pageRecords[0].Id : null);
    }

    public async Task<AgentSessionDetailDto> SwitchActiveBranchAsync(
        Guid userId,
        Guid sessionId,
        SwitchAgentBranchRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (authContext, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);

        var session = await db.AgentSessions
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.OwnerUserId == userId, ct)
            ?? throw ApiException.NotFound("AGENT_SESSION_NOT_FOUND", "会话不存在或无权访问");

        if (!string.IsNullOrWhiteSpace(request.RowVersion))
        {
            session.CheckVersion(request.RowVersion);
        }

        var allMessages = await db.AgentMessages.AsNoTracking()
            .Where(m => m.SessionId == sessionId && m.OwnerUserId == userId)
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.Id)
            .ToListAsync(ct);

        if (!allMessages.Any(m => m.Id == request.TargetMessageId))
        {
            throw ApiException.NotFound("AGENT_MESSAGE_NOT_FOUND", "目标分支消息不存在");
        }

        var resolved = ResolveMessageTree(allMessages, request.TargetMessageId);
        session.ActiveLeafMessageId = resolved.EffectiveLeafId;
        session.PendingApprovalsJson = null;
        session.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        session.RowVersion = Guid.NewGuid();
        _ = traceId;

        await db.SaveChangesAsync(ct);
        return await BuildSessionDetailAsync(userId, authContext, session, allMessages, ct);
    }

    public async Task<AgentMessageFeedbackDto> SubmitMessageFeedbackAsync(
        Guid userId,
        Guid sessionId,
        Guid messageId,
        SubmitAgentMessageFeedbackRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (authContext, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var normalizedRating = request.Rating?.Trim().ToLowerInvariant();
        if (normalizedRating is not (AgentMessageFeedbackRatings.Positive or AgentMessageFeedbackRatings.Negative))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "反馈类型仅支持 positive 或 negative");
        }

        var session = await db.AgentSessions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.Id == sessionId && s.OwnerUserId == userId, ct)
            ?? throw ApiException.NotFound("AGENT_SESSION_NOT_FOUND", "会话不存在或无权访问");

        var targetMsg = await db.AgentMessages.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == messageId && m.SessionId == sessionId && m.OwnerUserId == userId, ct)
            ?? throw ApiException.NotFound("AGENT_MESSAGE_NOT_FOUND", "目标消息不存在或无权访问");

        if (!string.Equals(targetMsg.Role, "assistant", StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "仅支持对智能体回复提交点赞或点踩反馈");
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var category = string.IsNullOrWhiteSpace(request.Category) ? null : request.Category.Trim();
        var comment = string.IsNullOrWhiteSpace(request.Comment) ? null : request.Comment.Trim();

        var existing = await db.AgentMessageFeedbacks
            .FirstOrDefaultAsync(f => f.MessageId == messageId && f.UserId == userId, ct);

        if (existing is null)
        {
            existing = new AgentMessageFeedbackRecord
            {
                Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
                MessageId = messageId,
                SessionId = sessionId,
                UserId = userId,
                Rating = normalizedRating,
                Category = category,
                Comment = comment,
                AgentNameSnapshot = session.AgentName,
                ProviderNameSnapshot = targetMsg.ProviderNameSnapshot ?? session.ProviderNameSnapshot ?? session.ProviderTypeSnapshot ?? session.ProviderSource,
                ModelSnapshot = targetMsg.ModelSnapshot ?? session.ModelSnapshot,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc
            };
            db.AgentMessageFeedbacks.Add(existing);
        }
        else
        {
            existing.Rating = normalizedRating;
            existing.Category = category;
            existing.Comment = comment;
            existing.UpdatedAtUtc = nowUtc;
        }

        _ = (authContext, traceId);

        await db.SaveChangesAsync(ct);
        return new AgentMessageFeedbackDto(existing.Rating, existing.Category, existing.Comment, existing.UpdatedAtUtc);
    }

    public async Task DeleteMessageFeedbackAsync(
        Guid userId,
        Guid sessionId,
        Guid messageId,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        _ = traceId;

        var existing = await db.AgentMessageFeedbacks
            .FirstOrDefaultAsync(f => f.MessageId == messageId && f.SessionId == sessionId && f.UserId == userId, ct);

        if (existing is null)
        {
            return;
        }

        db.AgentMessageFeedbacks.Remove(existing);

        await db.SaveChangesAsync(ct);
    }

    public async Task<PreparedAgentRun> PrepareReloadRunAsync(
        Guid userId,
        Guid sessionId,
        Guid targetMessageId,
        ReloadAgentMessageRequest request,
        CancellationToken ct)
    {
        var (authContext, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);

        if (usageService is not null)
        {
            await usageService.EnsureWithinBudgetAsync(userId, ct);
        }

        var session = await LoadAndValidateSessionForRunAsync(userId, sessionId, request.RowVersion, ct);
        var allMessages = await db.AgentMessages.AsNoTracking()
            .Where(m => m.SessionId == sessionId && m.OwnerUserId == userId)
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.Id)
            .ToListAsync(ct);

        var tree = ResolveMessageTree(allMessages, targetMessageId);
        var target = allMessages.FirstOrDefault(m => m.Id == targetMessageId)
            ?? throw ApiException.NotFound("AGENT_MESSAGE_NOT_FOUND", "待重新生成的消息不存在");

        var parentMap = tree.BranchNodes.ToDictionary(n => n.Id, n => n.ParentMessageId);
        AgentMessageRecord userPromptRecord;
        if (string.Equals(target.Role, "user", StringComparison.OrdinalIgnoreCase))
        {
            userPromptRecord = target;
        }
        else
        {
            var messageById = allMessages.ToDictionary(m => m.Id);
            var visited = new HashSet<Guid> { target.Id };
            var cursor = parentMap.GetValueOrDefault(target.Id);
            AgentMessageRecord? ancestorUser = null;
            while (cursor.HasValue && visited.Add(cursor.Value) && messageById.TryGetValue(cursor.Value, out var candidate))
            {
                if (string.Equals(candidate.Role, "user", StringComparison.OrdinalIgnoreCase))
                {
                    ancestorUser = candidate;
                    break;
                }
                cursor = parentMap.GetValueOrDefault(candidate.Id);
            }

            userPromptRecord = ancestorUser
                ?? throw ApiException.BadRequest("AGENT_RELOAD_INVALID_TARGET", "无法定位该回复对应的用户提问消息");
        }

        // Branch history ends strictly BEFORE userPromptRecord so the model regenerates cleanly from that user prompt
        var parentBeforeUser = parentMap.GetValueOrDefault(userPromptRecord.Id);
        var (ancestorTurns, legacyCutoff, skipLegacy) = ComputeBranchHistoryScope(allMessages, parentBeforeUser);

        var profile = await ResolveProfileForExecutionOrThrowAsync(session.AgentName, authContext, ct);
        ResolvedSessionClient resolvedClient;
        string? overrideProviderName = null;
        string? overrideModel = null;
        if (request.ProviderId.HasValue || !string.IsNullOrWhiteSpace(request.Model))
        {
            var binding = await providerService.ResolveBindingForNewSessionAsync(
                request.ProviderId ?? session.ProviderId,
                request.Model ?? session.ModelSnapshot,
                ct);
            var tempSession = new AgentSessionRecord
            {
                Id = session.Id,
                ProviderId = binding.ProviderId,
                ProviderSource = binding.ProviderSource,
                ProviderNameSnapshot = binding.ProviderNameSnapshot,
                ProviderTypeSnapshot = binding.ProviderTypeSnapshot,
                EndpointHostSnapshot = binding.EndpointHostSnapshot,
                ModelSnapshot = binding.ModelSnapshot
            };
            resolvedClient = await providerService.ResolveClientForPinnedSessionAsync(tempSession, ct);
            overrideProviderName = binding.ProviderNameSnapshot ?? binding.ProviderTypeSnapshot;
            overrideModel = binding.ModelSnapshot;
        }
        else
        {
            resolvedClient = await providerService.ResolveClientForPinnedSessionAsync(session, ct);
        }

        var runtimeSettings = await ResolveRuntimeSettingsAsync(ct);
        var parsedEffort = ParseReasoningEffort(request.ReasoningEffort);
        var effectiveEffort = parsedEffort ?? ParseReasoningEffort(profile.DefaultReasoningEffort);
        var effectiveTemperature = profile.TemperatureOverride ?? resolvedClient.Temperature;
        var effectiveMaxOutputTokens = profile.MaxOutputTokensOverride ?? resolvedClient.MaxOutputTokens;
        var effectiveMaxToolRounds = profile.MaxToolRoundsOverride ?? runtimeSettings.MaxToolRounds;
        var effectiveRequireApproval = runtimeSettings.RequireApproval || profile.ForceApprovalForWriteTools;

        return new PreparedAgentRun(
            SessionRecord: session,
            AuthContext: authContext,
            Profile: profile,
            ClientResolution: resolvedClient.Resolution,
            Temperature: effectiveTemperature,
            MaxOutputTokens: effectiveMaxOutputTokens,
            MaxToolRounds: effectiveMaxToolRounds,
            RequireApprovalForWriteTools: effectiveRequireApproval,
            CompactionEnabled: runtimeSettings.CompactionEnabled,
            CompactionTokenBudget: AgentCompactionFactory.ResolveEffectiveTokenBudget(
                runtimeSettings.CompactionTokenBudget,
                resolvedClient.ContextWindowTokens,
                effectiveMaxOutputTokens),
            OutputRedactionEnabled: runtimeSettings.OutputRedactionEnabled,
            InputMessages: [new ChatMessage(ChatRole.User, userPromptRecord.Content)],
            UserDisplayMessage: null,
            RawAttachments: [],
            UserAttachments: [],
            ResolvedApproval: null,
            ApprovalDecision: null,
            ReasoningEffort: effectiveEffort,
            ParentMessageId: userPromptRecord.Id,
            AllowedAncestorTurnIds: ancestorTurns,
            LegacyHistoryCutoffUtc: legacyCutoff,
            SkipLegacyNullTurnHistory: skipLegacy,
            OverrideProviderNameSnapshot: overrideProviderName,
            OverrideModelSnapshot: overrideModel,
            ClearPendingApprovalsOnCommit: true,
            SuggestionSourceUserMessage: userPromptRecord.Content);
    }

    public async Task<PreparedAgentRun> PrepareEditRunAsync(
        Guid userId,
        Guid sessionId,
        Guid targetMessageId,
        EditAgentMessageRequest request,
        CancellationToken ct)
    {
        var (authContext, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var editedText = request.Message?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(editedText) || editedText.Length > 8000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "编辑后的提问内容不能为空且不能超过 8000 个字符");
        }

        if (usageService is not null)
        {
            await usageService.EnsureWithinBudgetAsync(userId, ct);
        }

        var session = await LoadAndValidateSessionForRunAsync(userId, sessionId, request.RowVersion, ct);
        var allMessages = await db.AgentMessages.AsNoTracking()
            .Where(m => m.SessionId == sessionId && m.OwnerUserId == userId)
            .OrderBy(m => m.CreatedAtUtc)
            .ThenBy(m => m.Id)
            .ToListAsync(ct);

        var target = allMessages.FirstOrDefault(m => m.Id == targetMessageId)
            ?? throw ApiException.NotFound("AGENT_MESSAGE_NOT_FOUND", "待编辑的消息不存在");

        if (!string.Equals(target.Role, "user", StringComparison.OrdinalIgnoreCase))
        {
            throw ApiException.BadRequest("AGENT_EDIT_INVALID_TARGET", "仅支持编辑用户消息并创建新分支");
        }

        var tree = ResolveMessageTree(allMessages, targetMessageId);
        var parentMap = tree.BranchNodes.ToDictionary(n => n.Id, n => n.ParentMessageId);
        var anchorParentId = parentMap.GetValueOrDefault(target.Id);
        var (ancestorTurns, legacyCutoff, skipLegacy) = ComputeBranchHistoryScope(allMessages, anchorParentId);

        var profile = await ResolveProfileForExecutionOrThrowAsync(session.AgentName, authContext, ct);
        var pinnedClient = await providerService.ResolveClientForPinnedSessionAsync(session, ct);
        var runtimeSettings = await ResolveRuntimeSettingsAsync(ct);
        var parsedEffort = ParseReasoningEffort(request.ReasoningEffort);
        var effectiveEffort = parsedEffort ?? ParseReasoningEffort(profile.DefaultReasoningEffort);
        var effectiveTemperature = profile.TemperatureOverride ?? pinnedClient.Temperature;
        var effectiveMaxOutputTokens = profile.MaxOutputTokensOverride ?? pinnedClient.MaxOutputTokens;
        var effectiveMaxToolRounds = profile.MaxToolRoundsOverride ?? runtimeSettings.MaxToolRounds;
        var effectiveRequireApproval = runtimeSettings.RequireApproval || profile.ForceApprovalForWriteTools;

        return new PreparedAgentRun(
            SessionRecord: session,
            AuthContext: authContext,
            Profile: profile,
            ClientResolution: pinnedClient.Resolution,
            Temperature: effectiveTemperature,
            MaxOutputTokens: effectiveMaxOutputTokens,
            MaxToolRounds: effectiveMaxToolRounds,
            RequireApprovalForWriteTools: effectiveRequireApproval,
            CompactionEnabled: runtimeSettings.CompactionEnabled,
            CompactionTokenBudget: AgentCompactionFactory.ResolveEffectiveTokenBudget(
                runtimeSettings.CompactionTokenBudget,
                pinnedClient.ContextWindowTokens,
                effectiveMaxOutputTokens),
            OutputRedactionEnabled: runtimeSettings.OutputRedactionEnabled,
            InputMessages: [new ChatMessage(ChatRole.User, editedText)],
            UserDisplayMessage: editedText,
            RawAttachments: [],
            UserAttachments: [],
            ResolvedApproval: null,
            ApprovalDecision: null,
            ReasoningEffort: effectiveEffort,
            ParentMessageId: anchorParentId,
            AllowedAncestorTurnIds: ancestorTurns,
            LegacyHistoryCutoffUtc: legacyCutoff,
            SkipLegacyNullTurnHistory: skipLegacy,
            ClearPendingApprovalsOnCommit: true,
            SuggestionSourceUserMessage: editedText);
    }

    private async Task<AgentSessionDetailDto> BuildSessionDetailAsync(
        Guid userId,
        UserAuthContext authContext,
        AgentSessionRecord session,
        IReadOnlyList<AgentMessageRecord> allMessages,
        CancellationToken ct)
    {
        var tree = ResolveMessageTree(allMessages, session.ActiveLeafMessageId);
        var totalActiveCount = tree.ActivePath.Count;
        var pageStart = Math.Max(0, totalActiveCount - DefaultSessionMessagePageSize);
        var visibleMessages = tree.ActivePath.Skip(pageStart).ToList();

        var feedbackMap = await LoadFeedbackMapAsync(userId, visibleMessages.Select(m => m.Id).ToList(), ct);
        var parentLookup = tree.BranchNodes.ToDictionary(n => n.Id, n => n.ParentMessageId);

        var providersById = await LoadReferencedProvidersAsync([session], ct);
        var (available, unavailableCode) = providerService.EvaluateSessionProviderAvailability(
            session,
            providersById,
            cachedEnvResolution: null);
        var agentAvailability = await EvaluateSessionAgentsAvailabilityAsync([session], authContext, ct);
        var (agentAvailable, agentUnavailableCode, agentDisplayName) = agentAvailability[session.AgentName];
        var runtimeSettings = await ResolveRuntimeSettingsAsync(ct);
        var boundProvider = session.ProviderId.HasValue && providersById.TryGetValue(session.ProviderId.Value, out var bp) ? bp : null;

        return MapDetail(
            session,
            visibleMessages,
            available,
            unavailableCode,
            boundProvider,
            runtimeSettings,
            agentAvailable,
            agentUnavailableCode,
            agentDisplayName,
            effectiveLeafId: tree.EffectiveLeafId,
            hasEarlierMessages: pageStart > 0,
            oldestLoadedMessageId: visibleMessages.Count > 0 ? visibleMessages[0].Id : null,
            branchNodes: tree.BranchNodes,
            parentLookup: parentLookup,
            feedbackMap: feedbackMap);
    }

    private async Task<Dictionary<Guid, AgentMessageFeedbackDto>> LoadFeedbackMapAsync(
        Guid userId,
        List<Guid> messageIds,
        CancellationToken ct)
    {
        if (messageIds.Count == 0)
        {
            return [];
        }

        var rows = await db.AgentMessageFeedbacks.AsNoTracking()
            .Where(f => f.UserId == userId && messageIds.Contains(f.MessageId))
            .ToListAsync(ct);

        return rows.ToDictionary(
            f => f.MessageId,
            f => new AgentMessageFeedbackDto(f.Rating, f.Category, f.Comment, f.UpdatedAtUtc));
    }

    private static AgentMessageDto MapMessageDto(
        AgentMessageRecord m,
        Guid? resolvedParentMessageId,
        AgentMessageFeedbackDto? feedback) => new(
        Id: m.Id,
        Role: m.Role,
        Content: m.Content,
        ToolCalls: ParseToolCalls(m.ToolCallsJson),
        Attachments: ParseAttachments(m.AttachmentsJson),
        ProviderNameSnapshot: m.ProviderNameSnapshot,
        ModelSnapshot: m.ModelSnapshot,
        TraceId: m.TraceId,
        InputTokens: m.InputTokens,
        OutputTokens: m.OutputTokens,
        CreatedAtUtc: m.CreatedAtUtc,
        ParentMessageId: resolvedParentMessageId ?? m.ParentMessageId,
        Status: string.IsNullOrWhiteSpace(m.Status) ? AgentMessageStatuses.Completed : m.Status,
        StatusDetail: ParseStatusDetail(m.StatusDetailJson),
        Timing: ParseMessageTiming(m.TimingJson),
        Feedback: feedback);

    private static AgentMessageStatusDetailDto? ParseStatusDetail(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<AgentMessageStatusDetailDto>(json, StorageJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static AgentMessageTimingDto? ParseMessageTiming(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            return JsonSerializer.Deserialize<AgentMessageTimingDto>(json, StorageJsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static List<AgentFollowUpSuggestionDto> ParseFollowUpSuggestions(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return [];
        try
        {
            return JsonSerializer.Deserialize<List<AgentFollowUpSuggestionDto>>(json, StorageJsonOptions) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    internal static string? TryCaptureRichJsonPayload(string? toolName, string raw)
    {
        if (string.IsNullOrWhiteSpace(toolName) || !RichPayloadToolNames.Contains(toolName) || string.IsNullOrWhiteSpace(raw))
        {
            return null;
        }

        var trimmed = raw.Trim();
        if (trimmed.Length <= MaxRichToolJsonLength
            && ((trimmed.StartsWith('{') && trimmed.EndsWith('}'))
                || (trimmed.StartsWith('[') && trimmed.EndsWith(']'))))
        {
            try
            {
                using var _ = JsonDocument.Parse(trimmed);
                return trimmed;
            }
            catch (JsonException)
            {
                return null;
            }
        }

        if (string.Equals(toolName, "search_knowledge_base", StringComparison.OrdinalIgnoreCase)
            || string.Equals(toolName, "search_knowledge", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseTextSearchResultsAsJson(trimmed);
        }

        return null;
    }

    private static string? TryParseTextSearchResultsAsJson(string formatted)
    {
        if (!formatted.Contains("SourceDocName:", StringComparison.Ordinal)
            && !formatted.Contains("Contents:", StringComparison.Ordinal))
        {
            return null;
        }

        var items = new List<object>();
        var blocks = formatted.Split(["\r\n----", "\n----"], StringSplitOptions.RemoveEmptyEntries);
        foreach (var block in blocks)
        {
            string? sourceName = null;
            string? sourceLink = null;
            var contentLines = new List<string>();
            var readingContent = false;

            foreach (var rawLine in block.Split('\n'))
            {
                var line = rawLine.TrimEnd('\r');
                if (line.StartsWith("SourceDocName:", StringComparison.Ordinal))
                {
                    sourceName = line["SourceDocName:".Length..].Trim();
                    readingContent = false;
                }
                else if (line.StartsWith("SourceDocLink:", StringComparison.Ordinal))
                {
                    sourceLink = line["SourceDocLink:".Length..].Trim();
                    readingContent = false;
                }
                else if (line.StartsWith("Contents:", StringComparison.Ordinal))
                {
                    var firstContent = line["Contents:".Length..].Trim();
                    if (firstContent.Length > 0)
                    {
                        contentLines.Add(firstContent);
                    }
                    readingContent = true;
                }
                else if (readingContent)
                {
                    contentLines.Add(line);
                }
            }

            if (sourceName is null && contentLines.Count == 0)
            {
                continue;
            }

            var documentTitle = sourceName ?? "Knowledge Chunk";
            double? rrfScore = null;
            var metaMatch = KnowledgeSourceMetaRegex().Match(documentTitle);
            if (metaMatch.Success)
            {
                documentTitle = metaMatch.Groups["title"].Value.Trim();
                if (double.TryParse(metaMatch.Groups["rrf"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedRrf))
                {
                    rrfScore = parsedRrf;
                }
            }

            var snippet = string.Join('\n', contentLines).Trim();
            if (snippet.Length > 360)
            {
                snippet = snippet[..360] + "…";
            }

            items.Add(new
            {
                documentTitle,
                sourceLink,
                content = snippet,
                rrfScore
            });

            if (items.Count >= 5)
            {
                break;
            }
        }

        if (items.Count == 0)
        {
            return null;
        }

        var json = JsonSerializer.Serialize(new { items }, StorageJsonOptions);
        return json.Length <= MaxRichToolJsonLength ? json : null;
    }

    private async Task<bool> IsFollowUpSuggestionsEnabledAsync(CancellationToken ct)
    {
        var raw = await settings.TryGetValueAsync(AgentsModule.SettingFollowUpSuggestionsEnabled, ct);
        return bool.TryParse(raw, out var flag) && flag;
    }

    private async Task<IReadOnlyList<AgentFollowUpSuggestionDto>> GenerateAndPersistFollowUpSuggestionsAsync(
        AgentSessionRecord sessionRecord,
        Guid userId,
        string userPrompt,
        string assistantReply,
        IChatClient chatClient,
        CancellationToken ct)
    {
        var locale = await ResolveUserLocaleAsync(db, userId, ct);
        var generated = await FollowUpSuggestionGenerator.GenerateAsync(
            chatClient,
            userPrompt,
            assistantReply,
            locale,
            loggerFactory.CreateLogger(nameof(FollowUpSuggestionGenerator)),
            ct);

        if (generated.Count == 0)
        {
            return [];
        }

        var dtos = generated
            .Select(item => new AgentFollowUpSuggestionDto(item.Title, item.Prompt))
            .ToList();

        sessionRecord.LastFollowUpSuggestionsJson = JsonSerializer.Serialize(dtos, StorageJsonOptions);
        await db.SaveChangesAsync(ct);
        return dtos;
    }
}
