using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using EnterpriseAdmin.Agents.Context;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed class AgentMemoryService(
    AppDbContext db,
    IServiceScopeFactory scopeFactory,
    IAuthorizationScopeService authScope,
    TimeProvider clock)
{
    private static readonly HashSet<string> ValidScopes = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentMemoryScopes.User,
        AgentMemoryScopes.Shared
    };

    private static readonly HashSet<string> ValidCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        AgentMemoryCategories.Preference,
        AgentMemoryCategories.Fact,
        AgentMemoryCategories.Procedure,
        AgentMemoryCategories.Constraint
    };

    public async Task<IReadOnlyList<AgentMemoryDto>> ListAsync(
        Guid userId,
        string? scope,
        string? category,
        string? moduleKey,
        string? keyword,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var canManage = actor.PermissionCodes.Contains(AgentsModule.Manage);

        var query = db.AgentMemories.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(scope))
        {
            var canonicalScope = NormalizeScope(scope);
            query = canonicalScope == AgentMemoryScopes.User
                ? query.Where(m => m.Scope == AgentMemoryScopes.User && m.OwnerUserId == userId)
                : query.Where(m => m.Scope == AgentMemoryScopes.Shared);
        }
        else
        {
            query = query.Where(m =>
                (m.Scope == AgentMemoryScopes.User && m.OwnerUserId == userId)
                || m.Scope == AgentMemoryScopes.Shared);
        }

        if (!string.IsNullOrWhiteSpace(category))
        {
            var canonicalCategory = NormalizeCategory(category);
            query = query.Where(m => m.Category == canonicalCategory);
        }

        if (!string.IsNullOrWhiteSpace(moduleKey))
        {
            var mod = moduleKey.Trim();
            query = query.Where(m => m.ModuleKey == mod);
        }

        var rows = await query
            .OrderByDescending(m => m.IsPinned)
            .ThenByDescending(m => m.Importance)
            .ThenByDescending(m => m.UpdatedAtUtc)
            .Take(200)
            .ToListAsync(ct);

        var kw = keyword?.Trim();
        return rows
            .Where(m => m.Scope == AgentMemoryScopes.User
                || canManage
                || string.IsNullOrWhiteSpace(m.RequiredPermission)
                || actor.PermissionCodes.Contains(m.RequiredPermission))
            .Where(m => string.IsNullOrWhiteSpace(kw)
                || m.Content.Contains(kw, StringComparison.OrdinalIgnoreCase)
                || m.Keywords.Contains(kw, StringComparison.OrdinalIgnoreCase))
            .Select(MapDto)
            .ToList();
    }

    public async Task<AgentMemoryDto> CreateAsync(
        Guid userId,
        CreateAgentMemoryRequest request,
        string traceId,
        CancellationToken ct,
        Guid? sourceSessionId = null)
    {
        var canonicalScope = NormalizeScope(request.Scope);
        var requiredPerm = canonicalScope == AgentMemoryScopes.Shared ? AgentsModule.Manage : AgentsModule.Chat;
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, requiredPerm), ct);
        _ = traceId;

        var canonicalCategory = NormalizeCategory(request.Category);
        var content = request.Content.Trim();
        if (string.IsNullOrWhiteSpace(content) || content.Length > 2000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "记忆内容长度须在 1 到 2000 个字符之间");
        }

        var keywords = BuildKeywords(request.Keywords, content);
        var importance = Math.Clamp(request.Importance, 1, 5);
        var ownerId = canonicalScope == AgentMemoryScopes.User ? userId : (Guid?)null;
        var moduleKey = string.IsNullOrWhiteSpace(request.ModuleKey) ? null : request.ModuleKey.Trim();
        var accessPerm = canonicalScope == AgentMemoryScopes.Shared && !string.IsNullOrWhiteSpace(request.RequiredPermission)
            ? request.RequiredPermission.Trim()
            : null;

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var duplicate = await db.AgentMemories
            .FirstOrDefaultAsync(m =>
                m.Scope == canonicalScope
                && m.OwnerUserId == ownerId
                && m.Content == content,
                ct);

        if (duplicate is not null)
        {
            duplicate.Category = canonicalCategory;
            duplicate.Keywords = keywords;
            duplicate.ModuleKey = moduleKey ?? duplicate.ModuleKey;
            duplicate.Importance = Math.Max(duplicate.Importance, importance);
            duplicate.IsPinned = duplicate.IsPinned || request.IsPinned;
            duplicate.UpdatedAtUtc = nowUtc;
            duplicate.RowVersion = Guid.NewGuid();
            await db.SaveChangesAsync(ct);
            return MapDto(duplicate);
        }

        var entity = new AgentMemoryRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Scope = canonicalScope,
            OwnerUserId = ownerId,
            ModuleKey = moduleKey,
            RequiredPermission = accessPerm,
            Category = canonicalCategory,
            Content = content,
            Keywords = keywords,
            SourceSessionId = sourceSessionId,
            Importance = importance,
            IsPinned = request.IsPinned,
            LastAccessedAtUtc = nowUtc,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };

        db.AgentMemories.Add(entity);

        await db.SaveChangesAsync(ct);
        return MapDto(entity);
    }

    public async Task<AgentMemoryDto> UpdateAsync(
        Guid userId,
        Guid id,
        UpdateAgentMemoryRequest request,
        string traceId,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var entity = await db.AgentMemories.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_MEMORY_NOT_FOUND", "长期记忆条目不存在");

        EnsureCanMutateMemory(entity, userId, actor.PermissionCodes);
        entity.CheckVersion(request.RowVersion);

        var content = request.Content.Trim();
        if (string.IsNullOrWhiteSpace(content) || content.Length > 2000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "记忆内容长度须在 1 到 2000 个字符之间");
        }

        entity.Category = NormalizeCategory(request.Category);
        entity.Content = content;
        entity.Keywords = BuildKeywords(request.Keywords, content);
        entity.ModuleKey = string.IsNullOrWhiteSpace(request.ModuleKey) ? null : request.ModuleKey.Trim();
        entity.RequiredPermission = entity.Scope == AgentMemoryScopes.Shared && !string.IsNullOrWhiteSpace(request.RequiredPermission)
            ? request.RequiredPermission.Trim()
            : null;
        entity.Importance = Math.Clamp(request.Importance, 1, 5);
        entity.IsPinned = request.IsPinned;
        entity.UpdatedAtUtc = clock.GetUtcNow().UtcDateTime;
        entity.RowVersion = Guid.NewGuid();
        _ = traceId;

        await db.SaveChangesAsync(ct);
        return MapDto(entity);
    }

    public async Task DeleteAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var entity = await db.AgentMemories.FirstOrDefaultAsync(m => m.Id == id, ct)
            ?? throw ApiException.NotFound("AGENT_MEMORY_NOT_FOUND", "长期记忆条目不存在");

        EnsureCanMutateMemory(entity, userId, actor.PermissionCodes);

        db.AgentMemories.Remove(entity);
        _ = traceId;

        await db.SaveChangesAsync(ct);
    }

    public EnterpriseMemoryContextProvider CreateContextProvider(
        IAgentUserContext userContext,
        Guid userId,
        Guid? sessionId,
        string? currentModuleKey,
        bool exposeMemoryTools = true)
    {
        var bridge = new ScopedAgentMemoryStoreBridge(
            scopeFactory,
            clock,
            userContext,
            userId,
            sessionId,
            currentModuleKey);
        return new EnterpriseMemoryContextProvider(bridge, exposeMemoryTools);
    }

    /// <summary>
    /// Optional post-turn asynchronous extraction of durable personal preferences or facts when user prompt signals durable context.
    /// Runs after the streaming response is already completed so zero latency is added to user TTFB.
    /// </summary>
    public async Task ExtractDurableMemoriesPostTurnAsync(
        Guid userId,
        Guid sessionId,
        string userPrompt,
        string assistantReply,
        string? moduleKey,
        IChatClient chatClient,
        CancellationToken ct)
    {
        if (!ShouldTriggerPostTurnExtraction(userPrompt))
        {
            return;
        }

        var extractionPrompt =
            "Extract at most 2 durable cross-session user preferences, responsibilities, or operational constraints explicitly stated by the user. " +
            "Ignore transient questions, secrets, or assistant guesses. " +
            "Return JSON matching the schema `{ \"items\": [{\"category\":\"Preference|Fact|Procedure|Constraint\",\"content\":\"...\",\"keywords\":\"...\",\"importance\":3}] }` (empty `items` array if none).\n\n" +
            $"User message:\n{userPrompt}\n\nAssistant reply:\n{(assistantReply.Length > 600 ? assistantReply[..600] : assistantReply)}";

        var response = await chatClient.GetResponseAsync(
            [new ChatMessage(ChatRole.User, extractionPrompt)],
            new ChatOptions
            {
                // Omit Temperature so reasoning models (OpenAI o-series / gpt-5 / Claude thinking) never reject the request.
                MaxOutputTokens = 300,
                ResponseFormat = ChatResponseFormat.ForJsonSchema<ExtractedMemoriesPayload>(
                    schemaName: "extracted_memories",
                    schemaDescription: "Up to 2 durable cross-session user memories extracted from the latest turn.")
            },
            ct);

        var items = ParseExtractedMemories(response.Text);
        if (items.Count == 0)
        {
            return;
        }

        foreach (var item in items.Take(2))
        {
            if (string.IsNullOrWhiteSpace(item.Content) || item.Content.Trim().Length < 4)
            {
                continue;
            }

            var category = ValidCategories.Contains(item.Category ?? string.Empty)
                ? NormalizeCategory(item.Category!)
                : AgentMemoryCategories.Fact;

            await CreateAsync(
                userId,
                new CreateAgentMemoryRequest(
                    Scope: AgentMemoryScopes.User,
                    Category: category,
                    Content: item.Content.Trim(),
                    Keywords: item.Keywords,
                    ModuleKey: moduleKey,
                    RequiredPermission: null,
                    Importance: Math.Clamp(item.Importance <= 0 ? 3 : item.Importance, 1, 5),
                    IsPinned: false),
                traceId: $"mem-extract-{sessionId:N}",
                ct: ct,
                sourceSessionId: sessionId);
        }
    }

    private static bool ShouldTriggerPostTurnExtraction(string prompt)
    {
        if (string.IsNullOrWhiteSpace(prompt) || prompt.Length < 6)
        {
            return false;
        }

        ReadOnlySpan<string> cues =
        [
            "记住", "以后都", "默认用", "我负责", "我的偏好", "不要再", "请始终",
            "remember", "i prefer", "always use", "i am responsible for", "my team owns"
        ];

        foreach (var cue in cues)
        {
            if (prompt.Contains(cue, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static List<ExtractedMemoryCandidate> ParseExtractedMemories(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return [];
        }

        var trimmed = text.Trim();
        var objStart = trimmed.IndexOf('{');
        var objEnd = trimmed.LastIndexOf('}');
        if (objStart >= 0 && objEnd > objStart)
        {
            try
            {
                var payload = JsonSerializer.Deserialize<ExtractedMemoriesPayload>(
                    trimmed[objStart..(objEnd + 1)],
                    JsonSerializerOptions.Web);
                if (payload?.Items is { Count: > 0 })
                {
                    return payload.Items;
                }
            }
            catch (JsonException)
            {
                // Fall through to legacy JSON array slicing.
            }
        }

        var arraySlice = ExtractJsonArraySlice(trimmed);
        if (string.IsNullOrWhiteSpace(arraySlice))
        {
            return [];
        }

        try
        {
            return JsonSerializer.Deserialize<List<ExtractedMemoryCandidate>>(arraySlice, JsonSerializerOptions.Web) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    private static string? ExtractJsonArraySlice(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var start = text.IndexOf('[');
        var end = text.LastIndexOf(']');
        return start >= 0 && end > start ? text[start..(end + 1)] : null;
    }

    private static void EnsureCanMutateMemory(AgentMemoryRecord entity, Guid userId, IReadOnlyCollection<string> permissionCodes)
    {
        if (entity.Scope == AgentMemoryScopes.Shared)
        {
            if (!permissionCodes.Contains(AgentsModule.Manage))
            {
                throw ApiException.Forbidden("FORBIDDEN", "仅拥有智能体管理权限（agents.manage）的管理员可修改或删除团队共享记忆");
            }

            return;
        }

        if (entity.OwnerUserId != userId)
        {
            throw ApiException.NotFound("AGENT_MEMORY_NOT_FOUND", "长期记忆条目不存在或无权操作");
        }
    }

    public static string NormalizeScope(string raw)
    {
        var trimmed = raw.Trim();
        if (string.Equals(trimmed, AgentMemoryScopes.Shared, StringComparison.OrdinalIgnoreCase))
        {
            return AgentMemoryScopes.Shared;
        }

        if (string.Equals(trimmed, AgentMemoryScopes.User, StringComparison.OrdinalIgnoreCase))
        {
            return AgentMemoryScopes.User;
        }

        throw ApiException.BadRequest("VALIDATION_ERROR", $"不支持的记忆作用域：{raw}（仅支持 User / Shared）");
    }

    public static string NormalizeCategory(string raw)
    {
        var trimmed = raw.Trim();
        foreach (var candidate in ValidCategories)
        {
            if (string.Equals(candidate, trimmed, StringComparison.OrdinalIgnoreCase))
            {
                return candidate;
            }
        }

        throw ApiException.BadRequest("VALIDATION_ERROR", $"不支持的记忆分类：{raw}（仅支持 Preference / Fact / Procedure / Constraint）");
    }

    private static string BuildKeywords(string? rawKeywords, string content)
    {
        if (!string.IsNullOrWhiteSpace(rawKeywords))
        {
            var trimmed = rawKeywords.Trim();
            return trimmed.Length > 400 ? trimmed[..400] : trimmed;
        }

        var preview = content.Length > 120 ? content[..120] : content;
        return preview;
    }

    private static AgentMemoryDto MapDto(AgentMemoryRecord m) => new(
        m.Id,
        m.Scope,
        m.OwnerUserId,
        m.ModuleKey,
        m.RequiredPermission,
        m.Category,
        m.Content,
        m.Keywords,
        m.SourceSessionId,
        m.Importance,
        m.IsPinned,
        m.LastAccessedAtUtc,
        m.CreatedAtUtc,
        m.UpdatedAtUtc,
        m.RowVersion.ToString("D"));

    private sealed record ExtractedMemoryCandidate(
        string? Category,
        string? Content,
        string? Keywords,
        int Importance);

    [Description("Structured list of durable user memories extracted from a conversation turn.")]
    private sealed class ExtractedMemoriesPayload
    {
        [JsonPropertyName("items")]
        [Description("At most 2 durable memories (empty list if none).")]
        public List<ExtractedMemoryCandidate> Items { get; set; } = [];
    }

    private sealed class ScopedAgentMemoryStoreBridge(
        IServiceScopeFactory scopeFactory,
        TimeProvider clock,
        IAgentUserContext userContext,
        Guid userId,
        Guid? sessionId,
        string? currentModuleKey) : IAgentMemoryStoreBridge
    {
        public async Task<IReadOnlyList<AgentLongTermMemoryItem>> RecallAsync(string? currentInput, int limit, CancellationToken ct)
        {
            using var scope = scopeFactory.CreateScope();
            var scopedDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var candidates = await scopedDb.AgentMemories.AsNoTracking()
                .Where(m => (m.Scope == AgentMemoryScopes.User && m.OwnerUserId == userId)
                    || m.Scope == AgentMemoryScopes.Shared)
                .OrderByDescending(m => m.IsPinned)
                .ThenByDescending(m => m.Importance)
                .ThenByDescending(m => m.UpdatedAtUtc)
                .Take(80)
                .ToListAsync(ct);

            var permitted = candidates
                .Where(m => m.Scope == AgentMemoryScopes.User
                    || string.IsNullOrWhiteSpace(m.RequiredPermission)
                    || userContext.HasPermission(m.RequiredPermission))
                .ToList();

            var inputTerms = string.IsNullOrWhiteSpace(currentInput)
                ? []
                : currentInput.Split([' ', '\t', '\r', '\n', ',', '.', '，', '。', '、', '/', '-'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Where(t => t.Length >= 2)
                    .Take(12)
                    .ToArray();

            var ranked = permitted
                .Select(m =>
                {
                    var score = (m.IsPinned ? 100 : 0) + m.Importance * 10;
                    if (!string.IsNullOrWhiteSpace(currentModuleKey)
                        && string.Equals(m.ModuleKey, currentModuleKey, StringComparison.OrdinalIgnoreCase))
                    {
                        score += 25;
                    }

                    foreach (var term in inputTerms)
                    {
                        if (m.Content.Contains(term, StringComparison.OrdinalIgnoreCase)
                            || m.Keywords.Contains(term, StringComparison.OrdinalIgnoreCase))
                        {
                            score += 15;
                        }
                    }

                    return (Memory: m, Score: score);
                })
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Memory.UpdatedAtUtc)
                .Take(Math.Clamp(limit, 1, 20))
                .Select(x => ToItem(x.Memory))
                .ToList();

            return ranked;
        }

        public async Task<AgentLongTermMemoryItem> SaveAsync(
            string content,
            string category,
            string? keywords,
            int importance,
            string scope,
            CancellationToken ct)
        {
            using var diScope = scopeFactory.CreateScope();
            var scopedDb = diScope.ServiceProvider.GetRequiredService<AppDbContext>();

            var targetScope = string.Equals(scope?.Trim(), AgentMemoryScopes.Shared, StringComparison.OrdinalIgnoreCase)
                && userContext.HasPermission(AgentsModule.Manage)
                    ? AgentMemoryScopes.Shared
                    : AgentMemoryScopes.User;

            var targetCategory = !string.IsNullOrWhiteSpace(category) && ValidCategories.Contains(category)
                ? NormalizeCategory(category)
                : AgentMemoryCategories.Fact;

            var trimmedContent = content.Trim();
            if (trimmedContent.Length > 2000)
            {
                trimmedContent = trimmedContent[..2000];
            }

            var ownerId = targetScope == AgentMemoryScopes.User ? userId : (Guid?)null;
            var nowUtc = clock.GetUtcNow().UtcDateTime;
            var existing = await scopedDb.AgentMemories.FirstOrDefaultAsync(
                m => m.Scope == targetScope && m.OwnerUserId == ownerId && m.Content == trimmedContent,
                ct);

            if (existing is not null)
            {
                existing.Category = targetCategory;
                existing.Keywords = BuildKeywords(keywords, trimmedContent);
                existing.Importance = Math.Clamp(importance, 1, 5);
                existing.LastAccessedAtUtc = nowUtc;
                existing.UpdatedAtUtc = nowUtc;
                existing.RowVersion = Guid.NewGuid();
                await scopedDb.SaveChangesAsync(ct);
                return ToItem(existing);
            }

            var entity = new AgentMemoryRecord
            {
                Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
                Scope = targetScope,
                OwnerUserId = ownerId,
                ModuleKey = currentModuleKey,
                RequiredPermission = null,
                Category = targetCategory,
                Content = trimmedContent,
                Keywords = BuildKeywords(keywords, trimmedContent),
                SourceSessionId = sessionId,
                Importance = Math.Clamp(importance, 1, 5),
                IsPinned = false,
                LastAccessedAtUtc = nowUtc,
                CreatedAtUtc = nowUtc,
                UpdatedAtUtc = nowUtc,
                RowVersion = Guid.NewGuid()
            };

            scopedDb.AgentMemories.Add(entity);
            await scopedDb.SaveChangesAsync(ct);
            return ToItem(entity);
        }

        public async Task<IReadOnlyList<AgentLongTermMemoryItem>> SearchAsync(
            string query,
            string? category,
            CancellationToken ct)
        {
            using var diScope = scopeFactory.CreateScope();
            var scopedDb = diScope.ServiceProvider.GetRequiredService<AppDbContext>();

            var dbQuery = scopedDb.AgentMemories.AsNoTracking()
                .Where(m => (m.Scope == AgentMemoryScopes.User && m.OwnerUserId == userId)
                    || m.Scope == AgentMemoryScopes.Shared);

            if (!string.IsNullOrWhiteSpace(category) && ValidCategories.Contains(category.Trim()))
            {
                var cat = NormalizeCategory(category);
                dbQuery = dbQuery.Where(m => m.Category == cat);
            }

            var rows = await dbQuery
                .OrderByDescending(m => m.IsPinned)
                .ThenByDescending(m => m.Importance)
                .ThenByDescending(m => m.UpdatedAtUtc)
                .Take(60)
                .ToListAsync(ct);

            var q = query?.Trim() ?? string.Empty;
            return rows
                .Where(m => m.Scope == AgentMemoryScopes.User
                    || string.IsNullOrWhiteSpace(m.RequiredPermission)
                    || userContext.HasPermission(m.RequiredPermission))
                .Where(m => string.IsNullOrEmpty(q)
                    || m.Content.Contains(q, StringComparison.OrdinalIgnoreCase)
                    || m.Keywords.Contains(q, StringComparison.OrdinalIgnoreCase))
                .Take(15)
                .Select(ToItem)
                .ToList();
        }

        public async Task<bool> ForgetAsync(Guid memoryId, CancellationToken ct)
        {
            using var diScope = scopeFactory.CreateScope();
            var scopedDb = diScope.ServiceProvider.GetRequiredService<AppDbContext>();

            var entity = await scopedDb.AgentMemories.FirstOrDefaultAsync(m => m.Id == memoryId, ct);
            if (entity is null)
            {
                return false;
            }

            if (entity.Scope == AgentMemoryScopes.Shared && !userContext.HasPermission(AgentsModule.Manage))
            {
                return false;
            }

            if (entity.Scope == AgentMemoryScopes.User && entity.OwnerUserId != userId)
            {
                return false;
            }

            scopedDb.AgentMemories.Remove(entity);
            await scopedDb.SaveChangesAsync(ct);
            return true;
        }

        private static AgentLongTermMemoryItem ToItem(AgentMemoryRecord m) => new(
            m.Id,
            m.Scope,
            m.Category,
            m.Content,
            m.Keywords,
            m.ModuleKey,
            m.Importance,
            m.IsPinned,
            m.UpdatedAtUtc);
    }
}
