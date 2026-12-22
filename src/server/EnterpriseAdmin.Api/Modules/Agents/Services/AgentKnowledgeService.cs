using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.Agents.AI;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed partial class AgentKnowledgeService(
    IAgentVectorKnowledgeStore vectorStore,
    AppDbContext db,
    IAuthorizationScopeService authScope,
    AgentProviderService providerService,
    ILoggerFactory loggerFactory,
    TimeProvider clock)
{
    public const string LexicalOnlyEmbeddingModel = "none";

    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9_-]{1,63}$", RegexOptions.CultureInvariant)]
    private static partial Regex SlugRegex();

    public async Task<AgentVectorStoreStatusDto> GetStatusAsync(Guid userId, bool forceRefresh, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        var s = await vectorStore.GetStatusAsync(forceRefresh, ct);
        return new AgentVectorStoreStatusDto(
            s.IsConfigured,
            s.IsConnected,
            s.IsPhysicallyIsolated,
            s.Host,
            s.DatabaseName,
            s.HasPgVectorExtension,
            s.HasPgTrgmExtension,
            s.VectorEngineMode,
            s.DbaEnablePgVectorSql,
            s.CollectionCount,
            s.DocumentCount,
            s.ChunkCount,
            s.ErrorCode,
            s.ErrorMessage);
    }

    public async Task<IReadOnlyList<AgentKnowledgeOptionDto>> ListOptionsForToolingAsync(CancellationToken ct)
    {
        var status = await vectorStore.GetStatusAsync(forceRefresh: false, ct);
        if (!status.IsConfigured || !status.IsConnected)
        {
            return [];
        }

        var rows = await vectorStore.ListCollectionsAsync(onlyEnabled: false, ct);
        return rows.Select(c => new AgentKnowledgeOptionDto(
            c.Id,
            c.Name,
            c.Slug,
            c.IsEnabled,
            c.DocumentCount,
            c.ChunkCount,
            c.RequiredPermission)).ToList();
    }

    public async Task<IReadOnlyList<AgentKnowledgeCollectionDto>> ListCollectionsAsync(Guid userId, CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        var canManage = actor.PermissionCodes.Contains(AgentsModule.Manage);
        var rows = await vectorStore.ListCollectionsAsync(onlyEnabled: !canManage, ct);
        var providerNames = await db.AgentProviders.AsNoTracking()
            .ToDictionaryAsync(p => p.Id, p => p.Name, ct);

        return rows
            .Where(c => canManage
                || string.IsNullOrWhiteSpace(c.RequiredPermission)
                || actor.PermissionCodes.Contains(c.RequiredPermission))
            .Select(c => MapCollectionDto(c, providerNames))
            .ToList();
    }

    public async Task<AgentKnowledgeCollectionDto> CreateCollectionAsync(
        Guid userId,
        CreateAgentKnowledgeCollectionRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        var slug = NormalizeAndValidateSlug(request.Slug);
        var name = request.Name.Trim();
        var description = request.Description.Trim();
        ValidateChunkingParams(request.ChunkSize, request.ChunkOverlap, request.VectorDimensions);

        var existing = await vectorStore.ListCollectionsAsync(onlyEnabled: false, ct);
        if (existing.Any(c => string.Equals(c.Slug, slug, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_KB_COLLECTION_SLUG_EXISTS", $"已存在标识为“{slug}”的知识库集合");
        }

        if (existing.Any(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_KB_COLLECTION_NAME_EXISTS", $"已存在名称为“{name}”的知识库集合");
        }

        if (request.EmbeddingProviderId.HasValue)
        {
            var providerExists = await db.AgentProviders.AsNoTracking()
                .AnyAsync(p => p.Id == request.EmbeddingProviderId.Value, ct);
            if (!providerExists)
            {
                throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "所选向量模型供应商不存在");
            }
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var entity = new VectorKnowledgeCollectionRecord(
            Id: Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Slug: slug,
            Name: name,
            Description: description,
            EmbeddingProviderId: request.EmbeddingProviderId,
            EmbeddingModel: request.EmbeddingModel.Trim(),
            VectorDimensions: request.VectorDimensions,
            ChunkSize: request.ChunkSize,
            ChunkOverlap: request.ChunkOverlap,
            RequiredPermission: string.IsNullOrWhiteSpace(request.RequiredPermission) ? null : request.RequiredPermission.Trim(),
            DocumentCount: 0,
            ChunkCount: 0,
            IsEnabled: request.IsEnabled,
            CreatedAtUtc: nowUtc,
            UpdatedAtUtc: nowUtc);

        var created = await vectorStore.CreateCollectionAsync(entity, ct);

        var providerNames = await db.AgentProviders.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return MapCollectionDto(created, providerNames);
    }

    public async Task<AgentKnowledgeCollectionDto> UpdateCollectionAsync(
        Guid userId,
        Guid id,
        UpdateAgentKnowledgeCollectionRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        var current = await vectorStore.GetCollectionByIdAsync(id, ct)
            ?? throw ApiException.NotFound("AGENT_KB_COLLECTION_NOT_FOUND", "知识库集合不存在");

        var name = request.Name.Trim();
        var description = request.Description.Trim();
        ValidateChunkingParams(request.ChunkSize, request.ChunkOverlap, request.VectorDimensions);

        var all = await vectorStore.ListCollectionsAsync(onlyEnabled: false, ct);
        if (all.Any(c => c.Id != id && string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_KB_COLLECTION_NAME_EXISTS", $"已存在名称为“{name}”的知识库集合");
        }

        if (request.EmbeddingProviderId.HasValue)
        {
            var providerExists = await db.AgentProviders.AsNoTracking()
                .AnyAsync(p => p.Id == request.EmbeddingProviderId.Value, ct);
            if (!providerExists)
            {
                throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "所选向量模型供应商不存在");
            }
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var next = current with
        {
            Name = name,
            Description = description,
            EmbeddingProviderId = request.EmbeddingProviderId,
            EmbeddingModel = request.EmbeddingModel.Trim(),
            VectorDimensions = request.VectorDimensions,
            ChunkSize = request.ChunkSize,
            ChunkOverlap = request.ChunkOverlap,
            RequiredPermission = string.IsNullOrWhiteSpace(request.RequiredPermission) ? null : request.RequiredPermission.Trim(),
            IsEnabled = request.IsEnabled,
            UpdatedAtUtc = nowUtc
        };

        var updated = await vectorStore.UpdateCollectionAsync(next, ct);

        var providerNames = await db.AgentProviders.AsNoTracking().ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        return MapCollectionDto(updated, providerNames);
    }

    public async Task DeleteCollectionAsync(Guid userId, Guid id, string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        _ = await vectorStore.GetCollectionByIdAsync(id, ct)
            ?? throw ApiException.NotFound("AGENT_KB_COLLECTION_NOT_FOUND", "知识库集合不存在");

        await vectorStore.DeleteCollectionAsync(id, ct);
    }

    public async Task<IReadOnlyList<AgentKnowledgeDocumentDto>> ListDocumentsAsync(
        Guid userId,
        Guid collectionId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        _ = await vectorStore.GetCollectionByIdAsync(collectionId, ct)
            ?? throw ApiException.NotFound("AGENT_KB_COLLECTION_NOT_FOUND", "知识库集合不存在");

        var docs = await vectorStore.ListDocumentsAsync(collectionId, ct);
        return docs.Select(MapDocumentDto).ToList();
    }

    public async Task<IReadOnlyList<AgentKnowledgeChunkDto>> ListDocumentChunksAsync(
        Guid userId,
        Guid documentId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        _ = await vectorStore.GetDocumentAsync(documentId, ct)
            ?? throw ApiException.NotFound("AGENT_KB_DOCUMENT_NOT_FOUND", "知识库文档不存在");

        var chunks = await vectorStore.ListDocumentChunksAsync(documentId, ct);
        return chunks.Select(c => new AgentKnowledgeChunkDto(
            c.Id,
            c.ChunkIndex,
            c.Content,
            c.TokenCount,
            HasEmbedding: c.EmbeddingValues is { Length: > 0 },
            EmbeddingDimensions: c.EmbeddingValues?.Length ?? 0)).ToList();
    }

    public async Task<AgentKnowledgeDocumentDto> IngestDocumentAsync(
        Guid userId,
        Guid collectionId,
        IngestAgentKnowledgeDocumentRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        var collection = await vectorStore.GetCollectionByIdAsync(collectionId, ct)
            ?? throw ApiException.NotFound("AGENT_KB_COLLECTION_NOT_FOUND", "知识库集合不存在");

        var stored = await IngestIntoCollectionCoreAsync(
            collection,
            title: request.Title.Trim(),
            content: request.Content,
            sourceType: string.IsNullOrWhiteSpace(request.SourceType) ? "Markdown" : request.SourceType.Trim(),
            sourceUri: string.IsNullOrWhiteSpace(request.SourceUri) ? null : request.SourceUri.Trim(),
            ct);

        return MapDocumentDto(stored);
    }

    public async Task DeleteDocumentAsync(Guid userId, Guid documentId, string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        _ = await vectorStore.GetDocumentAsync(documentId, ct)
            ?? throw ApiException.NotFound("AGENT_KB_DOCUMENT_NOT_FOUND", "知识库文档不存在");

        await vectorStore.DeleteDocumentAsync(documentId, ct);
    }

    public async Task<SyncKnowledgeDiagnosesResponseDto> SyncAlertDiagnosesAsync(
        Guid userId,
        Guid collectionId,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        var collection = await vectorStore.GetCollectionByIdAsync(collectionId, ct)
            ?? throw ApiException.NotFound("AGENT_KB_COLLECTION_NOT_FOUND", "知识库集合不存在");

        var diagnoses = await db.AgentAlertDiagnoses.AsNoTracking()
            .Where(d => d.Status == AgentAlertDiagnosisStatus.Succeeded && d.Summary != null)
            .OrderByDescending(d => d.CompletedAtUtc ?? d.CreatedAtUtc)
            .Take(100)
            .ToListAsync(ct);

        var incidentIds = diagnoses.Select(d => d.AlertIncidentId).Distinct().ToList();
        var incidents = await db.AlertIncidents.AsNoTracking()
            .Where(i => incidentIds.Contains(i.Id))
            .Select(i => new { i.Id, i.RuleKey, i.RuleName, i.Severity, i.Scope })
            .ToDictionaryAsync(i => i.Id, ct);

        var syncedCount = 0;
        var totalChunks = 0;
        foreach (var diag in diagnoses)
        {
            incidents.TryGetValue(diag.AlertIncidentId, out var incident);
            var ruleName = incident?.RuleName ?? incident?.RuleKey ?? $"AlertIncident-{diag.AlertIncidentId:N}";
            var sb = new StringBuilder();
            sb.AppendLine(CultureInfo.InvariantCulture, $"# 历史告警 AI 根因诊断：{ruleName}");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- 告警事件 ID: `{diag.AlertIncidentId:D}`");
            sb.AppendLine(CultureInfo.InvariantCulture, $"- 诊断追踪号 TraceId: `{diag.TraceId}`");
            if (incident is not null)
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"- 告警级别: `{incident.Severity}` | 规则标识: `{incident.RuleKey}` | 范围: `{incident.Scope}`");
            }

            sb.AppendLine(CultureInfo.InvariantCulture, $"- 置信度: `{diag.Confidence ?? "Medium"}`");
            sb.AppendLine();
            sb.AppendLine("## 诊断摘要");
            sb.AppendLine(diag.Summary);
            if (!string.IsNullOrWhiteSpace(diag.ProbableRootCause))
            {
                sb.AppendLine();
                sb.AppendLine("## 可能根因");
                sb.AppendLine(diag.ProbableRootCause);
            }

            var stored = await IngestIntoCollectionCoreAsync(
                collection,
                title: $"告警根因：{ruleName} ({diag.CreatedAtUtc:yyyy-MM-dd HH:mm})",
                content: sb.ToString(),
                sourceType: "AlertDiagnosis",
                sourceUri: $"diagnosis:{diag.Id:D}",
                ct);

            syncedCount++;
            totalChunks += stored.ChunkCount;
        }

        return new SyncKnowledgeDiagnosesResponseDto(
            TotalSucceededDiagnoses: diagnoses.Count,
            SyncedCount: syncedCount,
            TotalChunksCreated: totalChunks);
    }

    public async Task<IReadOnlyList<AgentKnowledgeSearchHitDto>> SearchAsync(
        Guid userId,
        AgentKnowledgeSearchRequest request,
        CancellationToken ct)
    {
        var (actor, _) = await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Chat), ct);
        await EnsureVectorStoreReadyOrThrowAsync(ct);

        var allEnabled = await vectorStore.ListCollectionsAsync(onlyEnabled: true, ct);
        var accessible = allEnabled
            .Where(c => string.IsNullOrWhiteSpace(c.RequiredPermission) || actor.PermissionCodes.Contains(c.RequiredPermission))
            .Where(c => request.CollectionIds is null || request.CollectionIds.Count == 0 || request.CollectionIds.Contains(c.Id))
            .ToList();

        if (accessible.Count == 0)
        {
            return [];
        }

        var hits = await ExecuteMultiCollectionHybridSearchAsync(accessible, request.Query.Trim(), request.TopK, ct);
        return hits.Select(h => new AgentKnowledgeSearchHitDto(
            h.ChunkId,
            h.CollectionId,
            h.CollectionSlug,
            h.CollectionName,
            h.DocumentId,
            h.DocumentTitle,
            h.SourceType,
            h.SourceUri,
            h.ChunkIndex,
            h.Content,
            h.TokenCount,
            h.VectorSimilarity,
            h.KeywordScore,
            h.RrfScore)).ToList();
    }

    public async Task<TextSearchProvider?> CreateTextSearchProviderForAgentAsync(
        IAgentUserContext userContext,
        string agentSlug,
        string knowledgeBindingMode,
        IReadOnlyList<Guid> allowedCollectionIds,
        string knowledgeSearchMode,
        CancellationToken ct)
    {
        if (string.Equals(knowledgeBindingMode, AgentToolBindingModes.None, StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var status = await vectorStore.GetStatusAsync(forceRefresh: false, ct);
        if (!status.IsConfigured || !status.IsConnected)
        {
            return null;
        }

        var enabledCollections = await vectorStore.ListCollectionsAsync(onlyEnabled: true, ct);
        var permitted = enabledCollections
            .Where(c => string.IsNullOrWhiteSpace(c.RequiredPermission) || userContext.HasPermission(c.RequiredPermission))
            .Where(c => string.Equals(knowledgeBindingMode, AgentToolBindingModes.All, StringComparison.OrdinalIgnoreCase)
                || allowedCollectionIds.Contains(c.Id))
            .ToList();

        if (permitted.Count == 0)
        {
            return null;
        }

        var searchBehavior = string.Equals(knowledgeSearchMode, AgentKnowledgeSearchModes.OnDemandFunctionCalling, StringComparison.OrdinalIgnoreCase)
            ? TextSearchProviderOptions.TextSearchBehavior.OnDemandFunctionCalling
            : TextSearchProviderOptions.TextSearchBehavior.BeforeAIInvoke;

        return new TextSearchProvider(
            async (query, innerCt) =>
            {
                if (string.IsNullOrWhiteSpace(query))
                {
                    return [];
                }

                var hits = await ExecuteMultiCollectionHybridSearchAsync(permitted, query.Trim(), topK: 5, innerCt);
                return hits.Select(h => new TextSearchProvider.TextSearchResult
                {
                    SourceName = $"[{h.CollectionName}] {h.DocumentTitle} (Chunk #{h.ChunkIndex + 1}, RRF={h.RrfScore:F4})",
                    SourceLink = h.SourceUri ?? $"kb://{h.CollectionSlug}/{h.DocumentId:D}#chunk-{h.ChunkIndex}",
                    Text = h.Content,
                    RawRepresentation = h
                });
            },
            new TextSearchProviderOptions
            {
                SearchTime = searchBehavior,
                FunctionToolName = "search_knowledge_base",
                FunctionToolDescription = "在企业独立向量知识库中执行混合语义与关键词（RRF）检索，获取相关排障规范、历史故障根因与业务知识片段。",
                RecentMessageMemoryLimit = 4,
                StateKey = $"ea_kb_{agentSlug}",
                ContextPrompt = "## 企业知识库检索参考（Hybrid RRF Knowledge Context）\n以下内容来自当前账号有权限访问的独立向量知识库，请优先结合这些权威片段作答：",
                CitationsPrompt = "若回答引用了上述知识库内容，请在结论末尾注明引用来源名称（如 `[集合名] 文档标题`）。"
            },
            loggerFactory);
    }

    private async Task<IReadOnlyList<VectorKnowledgeSearchHit>> ExecuteMultiCollectionHybridSearchAsync(
        IReadOnlyList<VectorKnowledgeCollectionRecord> collections,
        string queryText,
        int topK,
        CancellationToken ct)
    {
        // Group collections by (EmbeddingProviderId, EmbeddingModel, VectorDimensions) so each embedding model
        // is invoked at most once per query even when an agent spans multiple collections.
        var groups = collections
            .GroupBy(c => (c.EmbeddingProviderId, Model: c.EmbeddingModel.Trim(), c.VectorDimensions))
            .ToList();

        var mergedHits = new List<VectorKnowledgeSearchHit>();
        foreach (var group in groups)
        {
            float[]? queryVector = null;
            if (!string.Equals(group.Key.Model, LexicalOnlyEmbeddingModel, StringComparison.OrdinalIgnoreCase))
            {
                var embClient = await providerService.ResolveEmbeddingGeneratorAsync(
                    group.Key.EmbeddingProviderId,
                    group.Key.Model,
                    group.Key.VectorDimensions,
                    ct);
                var generated = await embClient.Resolution.EmbeddingGenerator!.GenerateAsync(
                    [queryText],
                    new EmbeddingGenerationOptions { Dimensions = group.Key.VectorDimensions },
                    ct);
                if (generated.Count > 0)
                {
                    queryVector = generated[0].Vector.ToArray();
                }
            }

            var groupHits = await vectorStore.HybridSearchAsync(
                group.Select(c => c.Id).ToList(),
                queryText,
                queryVector,
                topK,
                ct);
            mergedHits.AddRange(groupHits);
        }

        return mergedHits
            .OrderByDescending(h => h.RrfScore)
            .ThenByDescending(h => h.VectorSimilarity ?? -1)
            .Take(Math.Clamp(topK, 1, 20))
            .ToList();
    }

    private async Task<VectorKnowledgeDocumentRecord> IngestIntoCollectionCoreAsync(
        VectorKnowledgeCollectionRecord collection,
        string title,
        string content,
        string sourceType,
        string? sourceUri,
        CancellationToken ct)
    {
        var normalizedContent = content.Replace("\r\n", "\n", StringComparison.Ordinal).Trim();
        if (string.IsNullOrWhiteSpace(normalizedContent))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "知识文档正文不能为空");
        }

        var segments = ChunkText(normalizedContent, collection.ChunkSize, collection.ChunkOverlap);
        List<float[]?> embeddings;

        if (string.Equals(collection.EmbeddingModel, LexicalOnlyEmbeddingModel, StringComparison.OrdinalIgnoreCase))
        {
            embeddings = segments.Select(_ => (float[]?)null).ToList();
        }
        else
        {
            var embClient = await providerService.ResolveEmbeddingGeneratorAsync(
                collection.EmbeddingProviderId,
                collection.EmbeddingModel,
                collection.VectorDimensions,
                ct);

            try
            {
                var generated = await embClient.Resolution.EmbeddingGenerator!.GenerateAsync(
                    segments,
                    new EmbeddingGenerationOptions { Dimensions = collection.VectorDimensions },
                    ct);
                if (generated.Count != segments.Count)
                {
                    throw ApiException.Conflict("AGENT_KB_EMBEDDING_FAILED", $"向量服务返回的分块数量（{generated.Count}）与请求分块数（{segments.Count}）不一致");
                }

                embeddings = generated.Select(e => (float[]?)e.Vector.ToArray()).ToList();
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                throw;
            }
            catch (ApiException)
            {
                throw;
            }
            catch (Exception ex)
            {
                throw ApiException.Conflict(
                    "AGENT_KB_EMBEDDING_FAILED",
                    $"调用向量模型“{collection.EmbeddingModel}”生成 Embedding 失败：{ex.Message}（若当前网关不支持向量接口，可将集合向量模型设为 none 使用全文+三元组混合检索，或绑定 OpenAI/Gemini/兼容向量供应商）");
            }
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var docId = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero));
        var contentHash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(normalizedContent)));

        var chunkRecords = new List<VectorKnowledgeChunkRecord>(segments.Count);
        for (var i = 0; i < segments.Count; i++)
        {
            var seg = segments[i];
            var metaJson = JsonSerializer.Serialize(
                new { title, sourceType, chunkIndex = i, totalChunks = segments.Count },
                StorageJsonOptions);
            chunkRecords.Add(new VectorKnowledgeChunkRecord(
                Id: Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
                CollectionId: collection.Id,
                DocumentId: docId,
                ChunkIndex: i,
                Content: seg,
                TokenCount: EstimateTokenCount(seg),
                MetadataJson: metaJson,
                EmbeddingValues: embeddings[i]));
        }

        var docRecord = new VectorKnowledgeDocumentRecord(
            Id: docId,
            CollectionId: collection.Id,
            Title: title,
            SourceType: sourceType,
            SourceUri: sourceUri,
            ContentHash: contentHash,
            Status: "Ready",
            ChunkCount: chunkRecords.Count,
            ErrorMessage: null,
            CreatedAtUtc: nowUtc,
            UpdatedAtUtc: nowUtc);

        return await vectorStore.UpsertDocumentWithChunksAsync(docRecord, chunkRecords, ct);
    }

    public static IReadOnlyList<string> ChunkText(string text, int chunkSize, int chunkOverlap)
    {
        var maxChars = Math.Clamp(chunkSize, 100, 4000);
        var overlapChars = Math.Clamp(chunkOverlap, 0, maxChars / 2);
        if (text.Length <= maxChars)
        {
            return [text];
        }

        var chunks = new List<string>();
        var start = 0;
        while (start < text.Length)
        {
            var end = Math.Min(start + maxChars, text.Length);
            if (end < text.Length)
            {
                // Prefer breaking on double newline, single newline, or sentence punctuation within the last 25% of the window.
                var minBreak = start + (int)(maxChars * 0.75);
                var breakIdx = FindPreferredBreak(text, minBreak, end);
                if (breakIdx > start)
                {
                    end = breakIdx;
                }
            }

            var slice = text[start..end].Trim();
            if (slice.Length > 0)
            {
                chunks.Add(slice);
            }

            if (end >= text.Length)
            {
                break;
            }

            start = Math.Max(start + 1, end - overlapChars);
        }

        return chunks;
    }

    private static int FindPreferredBreak(string text, int minPos, int maxPos)
    {
        for (var i = maxPos - 1; i >= minPos; i--)
        {
            if (text[i] == '\n' && i > minPos && text[i - 1] == '\n')
            {
                return i + 1;
            }
        }

        for (var i = maxPos - 1; i >= minPos; i--)
        {
            if (text[i] is '\n' or '。' or '！' or '？' or '.' or ';')
            {
                return i + 1;
            }
        }

        return maxPos;
    }

    private static int EstimateTokenCount(string text)
    {
        var cjk = 0;
        var ascii = 0;
        foreach (var ch in text)
        {
            if (ch > 0x7F)
            {
                cjk++;
            }
            else
            {
                ascii++;
            }
        }

        return Math.Max(1, cjk + (ascii + 3) / 4);
    }

    private async Task EnsureVectorStoreReadyOrThrowAsync(CancellationToken ct)
    {
        var status = await vectorStore.GetStatusAsync(forceRefresh: false, ct);
        if (!status.IsConfigured)
        {
            throw ApiException.Conflict(
                status.ErrorCode ?? "AGENT_KB_VECTOR_DB_UNCONFIGURED",
                status.ErrorMessage ?? "尚未配置独立向量数据库连接串（ConnectionStrings:AgentVectorDb）");
        }

        if (!status.IsPhysicallyIsolated)
        {
            throw ApiException.Conflict(
                status.ErrorCode ?? "AGENT_KB_VECTOR_DB_NOT_ISOLATED",
                status.ErrorMessage ?? "独立向量数据库不能与主框架数据库共用同一实例");
        }

        if (!status.IsConnected)
        {
            throw ApiException.Conflict(
                status.ErrorCode ?? "AGENT_KB_VECTOR_DB_CONNECT_FAILED",
                status.ErrorMessage ?? "无法连接独立向量数据库");
        }
    }

    private static string NormalizeAndValidateSlug(string rawSlug)
    {
        var slug = rawSlug.Trim().ToLowerInvariant();
        if (!SlugRegex().IsMatch(slug))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "集合标识（Slug）须为 2-64 位小写字母、数字、连字符或下划线");
        }

        return slug;
    }

    private static void ValidateChunkingParams(int chunkSize, int chunkOverlap, int vectorDimensions)
    {
        if (chunkSize is < 200 or > 4000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "分块大小（ChunkSize）须在 200 到 4000 字符之间");
        }

        if (chunkOverlap < 0 || chunkOverlap >= chunkSize)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "分块重叠（ChunkOverlap）不能大于或等于分块大小");
        }

        if (vectorDimensions is < 64 or > 4096)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "向量维度须在 64 到 4096 之间");
        }
    }

    private static AgentKnowledgeCollectionDto MapCollectionDto(
        VectorKnowledgeCollectionRecord c,
        Dictionary<Guid, string> providerNames) => new(
        c.Id,
        c.Slug,
        c.Name,
        c.Description,
        c.EmbeddingProviderId,
        c.EmbeddingProviderId.HasValue && providerNames.TryGetValue(c.EmbeddingProviderId.Value, out var pn) ? pn : null,
        c.EmbeddingModel,
        c.VectorDimensions,
        c.ChunkSize,
        c.ChunkOverlap,
        c.RequiredPermission,
        c.DocumentCount,
        c.ChunkCount,
        c.IsEnabled,
        c.CreatedAtUtc,
        c.UpdatedAtUtc);

    private static AgentKnowledgeDocumentDto MapDocumentDto(VectorKnowledgeDocumentRecord d) => new(
        d.Id,
        d.CollectionId,
        d.Title,
        d.SourceType,
        d.SourceUri,
        d.ContentHash,
        d.Status,
        d.ChunkCount,
        d.ErrorMessage,
        d.CreatedAtUtc,
        d.UpdatedAtUtc);
}
