using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Clients;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Mcp;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed record ResolvedSessionClient(
    AgentClientResolution Resolution,
    double Temperature,
    int MaxOutputTokens,
    int? ContextWindowTokens = null);

public sealed record SessionProviderBinding(
    Guid? ProviderId,
    string ProviderSource,
    string? ProviderNameSnapshot,
    string ProviderTypeSnapshot,
    string? EndpointHostSnapshot,
    string ModelSnapshot);

public sealed record CatalogProviderSummary(
    bool IsConfigured,
    string ProviderSource,
    Guid? DefaultProviderId,
    string? DefaultProviderName,
    string Provider,
    string Model,
    string? EndpointHost,
    string? UnconfiguredReason,
    IReadOnlyList<AgentProviderOptionDto> Providers);

public sealed record ResolvedEmbeddingClient(
    AgentEmbeddingResolution Resolution,
    Guid? ProviderId,
    string? ProviderName);

public sealed partial class AgentProviderService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IAgentChatClientFactory chatClientFactory,
    IHttpClientFactory httpClientFactory,
    IDataProtectionProvider dataProtectionProvider,
    IOptionsMonitor<AgentProviderOptions> optionsMonitor,
    ILogger<AgentProviderService> logger,
    TimeProvider clock,
    IAgentEmbeddingGeneratorFactory? embeddingClientFactory = null)
{
    public const string ApiKeyProtectionPurpose = "EnterpriseAdmin.Agents.ProviderApiKey.v1";
    public const string ModelDiscoveryHttpClientName = "EnterpriseAdmin.Agents.ModelDiscovery";
    private const int MaxDiscoveredModels = 500;

    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IDataProtector _apiKeyProtector =
        dataProtectionProvider.CreateProtector(ApiKeyProtectionPurpose);

    public async Task<IReadOnlyList<AgentProviderDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);

        var rows = await db.AgentProviders.AsNoTracking()
            .OrderByDescending(p => p.IsDefault)
            .ThenBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(ct);

        return rows.Select(MapDto).ToList();
    }

    public async Task<AgentProviderDto> CreateAsync(
        Guid userId,
        CreateAgentProviderRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var validated = await ValidatePayloadAsync(
            excludeId: null,
            name: request.Name,
            providerType: request.ProviderType,
            rawEndpoint: request.Endpoint,
            models: request.Models,
            defaultModel: request.DefaultModel,
            requestTimeoutSeconds: request.RequestTimeoutSeconds,
            temperature: request.Temperature,
            maxOutputTokens: request.MaxOutputTokens,
            contextWindowTokens: request.ContextWindowTokens,
            isEnabled: request.IsEnabled,
            isDefault: request.IsDefault,
            ct);

        var rawKey = string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim();
        if (rawKey is null && !OpenAICompatibleAgentChatClientFactory.IsLoopbackKeyOptional(validated.ProviderType, validated.ResolvedEndpoint))
        {
            throw ApiException.BadRequest("AGENT_API_KEY_MISSING", "当前供应商类型与网关地址必须提供 API Key",
                new Dictionary<string, string[]> { ["apiKey"] = ["请输入有效的 API Key"] });
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var entity = new AgentProviderRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Name = validated.Name,
            ProviderType = validated.ProviderType,
            Endpoint = validated.NormalizedEndpoint,
            EncryptedApiKey = rawKey is null ? null : _apiKeyProtector.Protect(rawKey),
            ApiKeyMask = rawKey is null ? null : MaskApiKey(rawKey),
            OrganizationId = string.IsNullOrWhiteSpace(request.OrganizationId) ? null : request.OrganizationId.Trim(),
            ModelsJson = JsonSerializer.Serialize(validated.Models, StorageJsonOptions),
            DefaultModel = validated.DefaultModel,
            RequestTimeoutSeconds = request.RequestTimeoutSeconds,
            Temperature = request.Temperature,
            MaxOutputTokens = request.MaxOutputTokens,
            ContextWindowTokens = request.ContextWindowTokens,
            IsEnabled = request.IsEnabled,
            IsDefault = request.IsDefault,
            SortOrder = request.SortOrder,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };

        await PersistWithDefaultGuardAsync(
            clearExistingDefaults: entity.IsDefault,
            excludeProviderId: null,
            applyChanges: () =>
            {
                db.AgentProviders.Add(entity);
            },
            ct);

        return MapDto(entity);
    }

    public async Task<AgentProviderDto> UpdateAsync(
        Guid userId,
        Guid providerId,
        UpdateAgentProviderRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentProviders.FirstOrDefaultAsync(p => p.Id == providerId, ct)
            ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "模型供应商配置不存在");

        entity.CheckVersion(request.RowVersion);

        var validated = await ValidatePayloadAsync(
            excludeId: providerId,
            name: request.Name,
            providerType: request.ProviderType,
            rawEndpoint: request.Endpoint,
            models: request.Models,
            defaultModel: request.DefaultModel,
            requestTimeoutSeconds: request.RequestTimeoutSeconds,
            temperature: request.Temperature,
            maxOutputTokens: request.MaxOutputTokens,
            contextWindowTokens: request.ContextWindowTokens,
            isEnabled: request.IsEnabled,
            isDefault: request.IsDefault,
            ct);

        var newKey = string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim();
        string? nextEncryptedKey = entity.EncryptedApiKey;
        string? nextMask = entity.ApiKeyMask;
        if (newKey is not null)
        {
            nextEncryptedKey = _apiKeyProtector.Protect(newKey);
            nextMask = MaskApiKey(newKey);
        }
        else if (request.ClearApiKey)
        {
            if (!OpenAICompatibleAgentChatClientFactory.IsLoopbackKeyOptional(validated.ProviderType, validated.ResolvedEndpoint))
            {
                throw ApiException.BadRequest("AGENT_API_KEY_MISSING", "仅本地环回兼容网关允许清空 API Key",
                    new Dictionary<string, string[]> { ["apiKey"] = ["当前供应商不支持清空 API Key"] });
            }

            nextEncryptedKey = null;
            nextMask = null;
        }
        else if (nextEncryptedKey is null
            && !OpenAICompatibleAgentChatClientFactory.IsLoopbackKeyOptional(validated.ProviderType, validated.ResolvedEndpoint))
        {
            throw ApiException.BadRequest("AGENT_API_KEY_MISSING", "当前供应商类型与网关地址必须提供 API Key",
                new Dictionary<string, string[]> { ["apiKey"] = ["请输入有效的 API Key"] });
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var shouldClearOtherDefaults = request.IsDefault && !entity.IsDefault;

        await PersistWithDefaultGuardAsync(
            clearExistingDefaults: shouldClearOtherDefaults,
            excludeProviderId: providerId,
            applyChanges: () =>
            {
                entity.Name = validated.Name;
                entity.ProviderType = validated.ProviderType;
                entity.Endpoint = validated.NormalizedEndpoint;
                entity.EncryptedApiKey = nextEncryptedKey;
                entity.ApiKeyMask = nextMask;
                entity.OrganizationId = string.IsNullOrWhiteSpace(request.OrganizationId) ? null : request.OrganizationId.Trim();
                entity.ModelsJson = JsonSerializer.Serialize(validated.Models, StorageJsonOptions);
                entity.DefaultModel = validated.DefaultModel;
                entity.RequestTimeoutSeconds = request.RequestTimeoutSeconds;
                entity.Temperature = request.Temperature;
                entity.MaxOutputTokens = request.MaxOutputTokens;
                entity.ContextWindowTokens = request.ContextWindowTokens;
                entity.IsEnabled = request.IsEnabled;
                entity.IsDefault = request.IsEnabled && request.IsDefault;
                entity.SortOrder = request.SortOrder;
                entity.UpdatedAtUtc = nowUtc;
                entity.RowVersion = Guid.NewGuid();
            },
            ct);

        return MapDto(entity);
    }

    public async Task<AgentProviderDto> SetDefaultAsync(
        Guid userId,
        Guid providerId,
        SetDefaultAgentProviderRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentProviders.FirstOrDefaultAsync(p => p.Id == providerId, ct)
            ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "模型供应商配置不存在");

        entity.CheckVersion(request.RowVersion);

        if (!entity.IsEnabled)
        {
            throw ApiException.Conflict("AGENT_PROVIDER_DISABLED", "已停用的模型供应商不能设为默认，请先启用");
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;

        await PersistWithDefaultGuardAsync(
            clearExistingDefaults: !entity.IsDefault,
            excludeProviderId: providerId,
            applyChanges: () =>
            {
                entity.IsDefault = true;
                entity.UpdatedAtUtc = nowUtc;
                entity.RowVersion = Guid.NewGuid();
            },
            ct);

        return MapDto(entity);
    }

    public async Task DeleteAsync(Guid userId, Guid providerId, string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentProviders.FirstOrDefaultAsync(p => p.Id == providerId, ct)
            ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "模型供应商配置不存在");

        // Explicitly detach referenced sessions so InMemory tests and PostgreSQL behave identically
        // (PostgreSQL FK also enforces ON DELETE SET NULL).
        var boundSessions = await db.AgentSessions
            .Where(s => s.ProviderId == providerId)
            .ToListAsync(ct);
        foreach (var session in boundSessions)
        {
            session.ProviderId = null;
        }

        db.AgentProviders.Remove(entity);

        await db.SaveChangesAsync(ct);
    }

    public async Task<TestAgentProviderResponseDto> TestConnectivityAsync(
        Guid userId,
        Guid providerId,
        TestAgentProviderRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentProviders.AsNoTracking().FirstOrDefaultAsync(p => p.Id == providerId, ct)
            ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "模型供应商配置不存在");

        var models = ParseModels(entity.ModelsJson);
        var targetModel = string.IsNullOrWhiteSpace(request.Model)
            ? entity.DefaultModel
            : request.Model.Trim();

        if (!models.Contains(targetModel, StringComparer.Ordinal))
        {
            throw ApiException.BadRequest("AGENT_MODEL_NOT_ALLOWED", $"模型“{targetModel}”不在供应商“{entity.Name}”的配置列表中");
        }

        var apiKey = UnprotectApiKeyOrThrow(entity.EncryptedApiKey);
        var opts = optionsMonitor.CurrentValue;
        var timeoutSeconds = Math.Clamp(entity.RequestTimeoutSeconds ?? opts.RequestTimeoutSeconds, 10, 30);

        if (!string.IsNullOrWhiteSpace(entity.Endpoint)
            && Uri.TryCreate(entity.Endpoint, UriKind.Absolute, out var testEndpointUri))
        {
            var (allowedHost, hostErr) = await McpEndpointSecurityValidator.ValidateResolvedHostAsync(
                testEndpointUri,
                opts.AllowPrivateNetworkProviderEndpoints,
                ct);
            if (!allowedHost)
            {
                return new TestAgentProviderResponseDto(
                    Succeeded: false,
                    Model: targetModel,
                    EndpointHost: testEndpointUri.Host,
                    LatencyMs: 0,
                    Message: hostErr == "AGENT_MCP_ENDPOINT_UNREACHABLE"
                        ? "无法解析网关域名，请检查 Endpoint 是否正确"
                        : MapUnconfiguredMessage("AGENT_ENDPOINT_BLOCKED"),
                    ErrorCode: "AGENT_ENDPOINT_BLOCKED");
            }
        }

        var resolution = chatClientFactory.Resolve(new AgentClientDescriptor(
            Provider: entity.ProviderType,
            Model: targetModel,
            Endpoint: entity.Endpoint,
            ApiKey: apiKey,
            OrganizationId: entity.OrganizationId,
            RequestTimeoutSeconds: timeoutSeconds));

        if (!resolution.IsReady || resolution.ChatClient is null)
        {
            var code = resolution.UnconfiguredReason ?? "AGENT_NOT_CONFIGURED";
            return new TestAgentProviderResponseDto(
                Succeeded: false,
                Model: targetModel,
                EndpointHost: resolution.EndpointHost,
                LatencyMs: 0,
                Message: MapUnconfiguredMessage(code),
                ErrorCode: code);
        }

        var sw = Stopwatch.StartNew();
        using var testCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        testCts.CancelAfter(TimeSpan.FromSeconds(timeoutSeconds));

        try
        {
            var response = await resolution.ChatClient.GetResponseAsync(
                [new ChatMessage(ChatRole.User, "Reply with OK.")],
                new ChatOptions { MaxOutputTokens = 8, Temperature = 0f },
                testCts.Token);
            sw.Stop();

            var replyPreview = string.IsNullOrWhiteSpace(response.Text) ? "OK" : response.Text.Trim();
            if (replyPreview.Length > 60)
            {
                replyPreview = $"{replyPreview[..60]}...";
            }

            return new TestAgentProviderResponseDto(
                Succeeded: true,
                Model: targetModel,
                EndpointHost: resolution.EndpointHost,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: $"连接成功（响应：{replyPreview}）",
                ErrorCode: null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            LogProviderTestFailed(logger, ex, entity.Id, targetModel, traceId);

            const string errorCode = "AGENT_PROVIDER_TEST_FAILED";

            return new TestAgentProviderResponseDto(
                Succeeded: false,
                Model: targetModel,
                EndpointHost: resolution.EndpointHost,
                LatencyMs: sw.ElapsedMilliseconds,
                Message: "连通性测试失败，请检查网关地址、API Key 与模型名称是否正确",
                ErrorCode: errorCode);
        }
    }

    public async Task<DiscoverAgentProviderModelsResponseDto> DiscoverModelsAsync(
        Guid userId,
        DiscoverAgentProviderModelsRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;

        var trimmedType = request.ProviderType?.Trim() ?? string.Empty;
        if (!AgentProviders.All.Contains(trimmedType))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "不支持的模型供应商类型",
                new Dictionary<string, string[]> { ["providerType"] = ["仅支持 OpenAI、AzureOpenAI、OpenAICompatible、Anthropic、GoogleGemini"] });
        }

        var opts = optionsMonitor.CurrentValue;
        var canonicalType = OpenAICompatibleAgentChatClientFactory.NormalizeProvider(trimmedType);
        if (!OpenAICompatibleAgentChatClientFactory.TryValidateEndpoint(
                canonicalType,
                request.Endpoint,
                opts.AllowPrivateNetworkProviderEndpoints,
                out var resolvedUri,
                out var endpointError))
        {
            var code = endpointError ?? "AGENT_ENDPOINT_INVALID";
            if (code == "AGENT_ENDPOINT_BLOCKED")
            {
                var blockedHost = Uri.TryCreate(request.Endpoint?.Trim(), UriKind.Absolute, out var parsedUri)
                    ? parsedUri.Host
                    : string.Empty;
                return new DiscoverAgentProviderModelsResponseDto(
                    Succeeded: false,
                    EndpointHost: blockedHost,
                    LatencyMs: 0,
                    Models: [],
                    Message: MapUnconfiguredMessage(code),
                    ErrorCode: code);
            }

            throw ApiException.BadRequest(code, MapUnconfiguredMessage(code),
                new Dictionary<string, string[]> { ["endpoint"] = [MapUnconfiguredMessage(code)] });
        }

        var modelsUri = BuildModelsDiscoveryUri(canonicalType, resolvedUri);
        var endpointHost = modelsUri.Host;

        var (allowedHost, hostErrorCode) = await McpEndpointSecurityValidator.ValidateResolvedHostAsync(
            modelsUri,
            allowPrivateNetwork: opts.AllowPrivateNetworkProviderEndpoints,
            ct);
        if (!allowedHost)
        {
            var code = hostErrorCode ?? "AGENT_ENDPOINT_BLOCKED";
            return new DiscoverAgentProviderModelsResponseDto(
                Succeeded: false,
                EndpointHost: endpointHost,
                LatencyMs: 0,
                Models: [],
                Message: code == "AGENT_MCP_ENDPOINT_UNREACHABLE"
                    ? "无法解析网关域名，请检查 Endpoint 是否正确"
                    : "该网关地址被安全策略拦截（禁止访问元数据或链路本地地址）",
                ErrorCode: "AGENT_ENDPOINT_BLOCKED");
        }

        string? apiKey = string.IsNullOrWhiteSpace(request.ApiKey) ? null : request.ApiKey.Trim();
        string? organizationId = string.IsNullOrWhiteSpace(request.OrganizationId) ? null : request.OrganizationId.Trim();

        if (request.ProviderId.HasValue)
        {
            var existing = await db.AgentProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == request.ProviderId.Value, ct)
                ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "模型供应商配置不存在");

            if (apiKey is null)
            {
                apiKey = UnprotectApiKeyOrThrow(existing.EncryptedApiKey);
            }

            if (organizationId is null && !string.IsNullOrWhiteSpace(existing.OrganizationId))
            {
                organizationId = existing.OrganizationId.Trim();
            }
        }

        if (apiKey is null && !OpenAICompatibleAgentChatClientFactory.IsLoopbackKeyOptional(canonicalType, resolvedUri))
        {
            return new DiscoverAgentProviderModelsResponseDto(
                Succeeded: false,
                EndpointHost: endpointHost,
                LatencyMs: 0,
                Models: [],
                Message: MapUnconfiguredMessage("AGENT_API_KEY_MISSING"),
                ErrorCode: "AGENT_API_KEY_MISSING");
        }

        using var httpRequest = new HttpRequestMessage(HttpMethod.Get, modelsUri);
        httpRequest.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (apiKey is not null)
        {
            if (canonicalType == AgentProviders.AzureOpenAI)
            {
                httpRequest.Headers.TryAddWithoutValidation("api-key", apiKey);
            }
            else if (canonicalType == AgentProviders.Anthropic)
            {
                httpRequest.Headers.TryAddWithoutValidation("x-api-key", apiKey);
                httpRequest.Headers.TryAddWithoutValidation("anthropic-version", "2023-06-01");
            }
            else if (canonicalType == AgentProviders.GoogleGemini)
            {
                httpRequest.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey);
            }
            else
            {
                httpRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            }
        }

        if (canonicalType == AgentProviders.OpenAI && organizationId is not null)
        {
            httpRequest.Headers.TryAddWithoutValidation("OpenAI-Organization", organizationId);
        }

        var sw = Stopwatch.StartNew();
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(15));
        var client = httpClientFactory.CreateClient(ModelDiscoveryHttpClientName);

        try
        {
            using var response = await client.SendAsync(httpRequest, HttpCompletionOption.ResponseHeadersRead, timeoutCts.Token);
            sw.Stop();

            if (response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
            {
                return new DiscoverAgentProviderModelsResponseDto(
                    Succeeded: false,
                    EndpointHost: endpointHost,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Models: [],
                    Message: $"鉴权失败（HTTP {(int)response.StatusCode}），请检查 API Key 是否有效",
                    ErrorCode: "AGENT_PROVIDER_AUTH_FAILED");
            }

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return new DiscoverAgentProviderModelsResponseDto(
                    Succeeded: false,
                    EndpointHost: endpointHost,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Models: [],
                    Message: "该网关未提供 /models 接口（HTTP 404），请手动输入模型名称",
                    ErrorCode: "AGENT_PROVIDER_MODELS_NOT_SUPPORTED");
            }

            if (!response.IsSuccessStatusCode)
            {
                return new DiscoverAgentProviderModelsResponseDto(
                    Succeeded: false,
                    EndpointHost: endpointHost,
                    LatencyMs: sw.ElapsedMilliseconds,
                    Models: [],
                    Message: $"拉取模型失败（HTTP {(int)response.StatusCode}），请检查网关地址与服务状态",
                    ErrorCode: "AGENT_PROVIDER_DISCOVER_FAILED");
            }

            var models = await ParseDiscoveredModelsAsync(canonicalType, response.Content, timeoutCts.Token);

            return new DiscoverAgentProviderModelsResponseDto(
                Succeeded: true,
                EndpointHost: endpointHost,
                LatencyMs: sw.ElapsedMilliseconds,
                Models: models,
                Message: models.Count > 0
                    ? $"已发现 {models.Count} 个可用模型"
                    : "网关返回了空的模型列表，请手动输入模型名称",
                ErrorCode: null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (JsonException ex)
        {
            sw.Stop();
            LogModelDiscoveryFailed(logger, ex, canonicalType, endpointHost, traceId);
            return new DiscoverAgentProviderModelsResponseDto(
                Succeeded: false,
                EndpointHost: endpointHost,
                LatencyMs: sw.ElapsedMilliseconds,
                Models: [],
                Message: "网关返回的模型列表 JSON 格式不兼容，请手动输入模型名称",
                ErrorCode: "AGENT_PROVIDER_DISCOVER_INVALID_RESPONSE");
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            sw.Stop();
            LogModelDiscoveryFailed(logger, ex, canonicalType, endpointHost, traceId);
            return new DiscoverAgentProviderModelsResponseDto(
                Succeeded: false,
                EndpointHost: endpointHost,
                LatencyMs: sw.ElapsedMilliseconds,
                Models: [],
                Message: ex is HttpRequestException
                    ? "无法连接模型网关，请检查地址与网络连通性"
                    : "拉取模型列表超时（15 秒），请稍后重试或手动输入",
                ErrorCode: "AGENT_PROVIDER_DISCOVER_FAILED");
        }
    }

    public async Task<CatalogProviderSummary> ResolveCatalogSummaryAsync(CancellationToken ct)
    {
        var opts = optionsMonitor.CurrentValue;
        var hasDbProviders = await db.AgentProviders.AsNoTracking().AnyAsync(ct);

        if (!hasDbProviders)
        {
            var envResolution = chatClientFactory.Resolve();
            return new CatalogProviderSummary(
                IsConfigured: envResolution.IsReady,
                ProviderSource: AgentProviderSources.Environment,
                DefaultProviderId: null,
                DefaultProviderName: null,
                Provider: envResolution.Provider,
                Model: envResolution.Model,
                EndpointHost: envResolution.EndpointHost,
                UnconfiguredReason: envResolution.UnconfiguredReason,
                Providers: []);
        }

        var enabledRows = await db.AgentProviders.AsNoTracking()
            .Where(p => p.IsEnabled)
            .OrderByDescending(p => p.IsDefault)
            .ThenBy(p => p.SortOrder)
            .ThenBy(p => p.Name)
            .ToListAsync(ct);

        var optionsList = enabledRows.Select(p => new AgentProviderOptionDto(
            Id: p.Id,
            Name: p.Name,
            ProviderType: p.ProviderType,
            EndpointHost: ExtractEndpointHost(p.ProviderType, p.Endpoint),
            DefaultModel: p.DefaultModel,
            Models: ParseModels(p.ModelsJson),
            IsDefault: p.IsDefault,
            ContextWindowTokens: p.ContextWindowTokens)).ToList();

        if (!opts.Enabled)
        {
            var first = optionsList.FirstOrDefault();
            return new CatalogProviderSummary(
                IsConfigured: false,
                ProviderSource: AgentProviderSources.Database,
                DefaultProviderId: first?.Id,
                DefaultProviderName: first?.Name,
                Provider: first?.ProviderType ?? opts.Provider,
                Model: first?.DefaultModel ?? opts.Model,
                EndpointHost: first?.EndpointHost,
                UnconfiguredReason: "AGENT_FEATURE_DISABLED",
                Providers: optionsList);
        }

        if (optionsList.Count == 0)
        {
            return new CatalogProviderSummary(
                IsConfigured: false,
                ProviderSource: AgentProviderSources.Database,
                DefaultProviderId: null,
                DefaultProviderName: null,
                Provider: AgentProviders.OpenAICompatible,
                Model: string.Empty,
                EndpointHost: null,
                UnconfiguredReason: "AGENT_NO_ENABLED_PROVIDER",
                Providers: []);
        }

        var primary = optionsList[0];
        return new CatalogProviderSummary(
            IsConfigured: true,
            ProviderSource: AgentProviderSources.Database,
            DefaultProviderId: primary.Id,
            DefaultProviderName: primary.Name,
            Provider: primary.ProviderType,
            Model: primary.DefaultModel,
            EndpointHost: primary.EndpointHost,
            UnconfiguredReason: null,
            Providers: optionsList);
    }

    public async Task<SessionProviderBinding> ResolveBindingForNewSessionAsync(
        Guid? requestedProviderId,
        string? requestedModel,
        CancellationToken ct)
    {
        var hasDbProviders = await db.AgentProviders.AsNoTracking().AnyAsync(ct);

        if (!hasDbProviders)
        {
            if (requestedProviderId.HasValue)
            {
                throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "指定的模型供应商不存在");
            }

            var envResolution = chatClientFactory.Resolve();
            var envModel = string.IsNullOrWhiteSpace(requestedModel)
                ? envResolution.Model
                : requestedModel.Trim();

            if (!string.Equals(envModel, envResolution.Model, StringComparison.Ordinal))
            {
                throw ApiException.BadRequest("AGENT_MODEL_NOT_ALLOWED", $"当前环境变量模式仅支持模型“{envResolution.Model}”");
            }

            return new SessionProviderBinding(
                ProviderId: null,
                ProviderSource: AgentProviderSources.Environment,
                ProviderNameSnapshot: null,
                ProviderTypeSnapshot: envResolution.Provider,
                EndpointHostSnapshot: envResolution.EndpointHost,
                ModelSnapshot: envModel);
        }

        AgentProviderRecord provider;
        if (requestedProviderId.HasValue)
        {
            provider = await db.AgentProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == requestedProviderId.Value, ct)
                ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "指定的模型供应商不存在");

            if (!provider.IsEnabled)
            {
                throw ApiException.Conflict("AGENT_PROVIDER_DISABLED", $"模型供应商“{provider.Name}”已停用，无法用于新建会话");
            }
        }
        else
        {
            provider = await db.AgentProviders.AsNoTracking()
                .Where(p => p.IsEnabled)
                .OrderByDescending(p => p.IsDefault)
                .ThenBy(p => p.SortOrder)
                .ThenBy(p => p.Name)
                .FirstOrDefaultAsync(ct)
                ?? throw new ApiException(
                    StatusCodes.Status503ServiceUnavailable,
                    "AGENT_NO_ENABLED_PROVIDER",
                    "当前没有已启用的模型供应商，请先在模型供应商管理中启用或新增配置");
        }

        var allowedModels = ParseModels(provider.ModelsJson);
        var selectedModel = string.IsNullOrWhiteSpace(requestedModel)
            ? provider.DefaultModel
            : requestedModel.Trim();

        if (!allowedModels.Contains(selectedModel, StringComparer.Ordinal))
        {
            throw ApiException.BadRequest(
                "AGENT_MODEL_NOT_ALLOWED",
                $"模型“{selectedModel}”不在供应商“{provider.Name}”的允许列表中",
                new Dictionary<string, string[]> { ["model"] = [$"请选择供应商“{provider.Name}”已配置的模型"] });
        }

        return new SessionProviderBinding(
            ProviderId: provider.Id,
            ProviderSource: AgentProviderSources.Database,
            ProviderNameSnapshot: provider.Name,
            ProviderTypeSnapshot: provider.ProviderType,
            EndpointHostSnapshot: ExtractEndpointHost(provider.ProviderType, provider.Endpoint),
            ModelSnapshot: selectedModel);
    }

    public async Task<ResolvedSessionClient> ResolveClientForPinnedSessionAsync(
        AgentSessionRecord session,
        CancellationToken ct)
    {
        var opts = optionsMonitor.CurrentValue;

        if (string.Equals(session.ProviderSource, AgentProviderSources.Database, StringComparison.Ordinal))
        {
            if (!session.ProviderId.HasValue)
            {
                throw ApiException.Conflict(
                    "AGENT_SESSION_PROVIDER_DELETED",
                    "该会话绑定的模型供应商已被删除，会话已切换为只读状态，请新建会话继续排查");
            }

            var provider = await db.AgentProviders.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == session.ProviderId.Value, ct)
                ?? throw ApiException.Conflict(
                    "AGENT_SESSION_PROVIDER_DELETED",
                    "该会话绑定的模型供应商已被删除，会话已切换为只读状态，请新建会话继续排查");

            if (!provider.IsEnabled)
            {
                throw ApiException.Conflict(
                    "AGENT_SESSION_PROVIDER_DISABLED",
                    $"该会话绑定的模型供应商“{provider.Name}”已停用，请重新启用该供应商或新建会话");
            }

            var apiKey = UnprotectApiKeyOrThrow(provider.EncryptedApiKey);
            var pinnedModel = string.IsNullOrWhiteSpace(session.ModelSnapshot)
                ? provider.DefaultModel
                : session.ModelSnapshot;

            var resolution = chatClientFactory.Resolve(new AgentClientDescriptor(
                Provider: provider.ProviderType,
                Model: pinnedModel,
                Endpoint: provider.Endpoint,
                ApiKey: apiKey,
                OrganizationId: provider.OrganizationId,
                RequestTimeoutSeconds: provider.RequestTimeoutSeconds ?? opts.RequestTimeoutSeconds));

            EnsureResolutionReady(resolution);

            return new ResolvedSessionClient(
                Resolution: resolution,
                Temperature: provider.Temperature ?? opts.Temperature,
                MaxOutputTokens: provider.MaxOutputTokens ?? opts.MaxOutputTokens,
                ContextWindowTokens: provider.ContextWindowTokens);
        }

        var envResolution = chatClientFactory.Resolve(session.ModelSnapshot);
        EnsureResolutionReady(envResolution);

        return new ResolvedSessionClient(
            Resolution: envResolution,
            Temperature: opts.Temperature,
            MaxOutputTokens: opts.MaxOutputTokens);
    }

    public sealed record BackgroundProviderResolution(
        bool IsReady,
        ResolvedSessionClient? Client,
        Guid? ProviderId,
        string? ProviderName,
        string? Model,
        string? UnavailableCode);

    public async Task<BackgroundProviderResolution> ResolveDefaultClientForBackgroundAsync(CancellationToken ct)
    {
        var opts = optionsMonitor.CurrentValue;
        if (!opts.Enabled)
        {
            return new(false, null, null, null, null, "AGENT_FEATURE_DISABLED");
        }

        var hasDbProviders = await db.AgentProviders.AsNoTracking().AnyAsync(ct);
        if (hasDbProviders)
        {
            var provider = await db.AgentProviders.AsNoTracking()
                .Where(p => p.IsEnabled)
                .OrderByDescending(p => p.IsDefault)
                .ThenBy(p => p.SortOrder)
                .ThenBy(p => p.Name)
                .FirstOrDefaultAsync(ct);

            if (provider is null)
            {
                return new(false, null, null, null, null, "AGENT_NO_ENABLED_PROVIDER");
            }

            string? apiKey;
            try
            {
                apiKey = UnprotectApiKeyOrThrow(provider.EncryptedApiKey);
            }
            catch (ApiException ex)
            {
                return new(false, null, provider.Id, provider.Name, provider.DefaultModel, ex.Code);
            }

            var resolution = chatClientFactory.Resolve(new AgentClientDescriptor(
                Provider: provider.ProviderType,
                Model: provider.DefaultModel,
                Endpoint: provider.Endpoint,
                ApiKey: apiKey,
                OrganizationId: provider.OrganizationId,
                RequestTimeoutSeconds: provider.RequestTimeoutSeconds ?? opts.RequestTimeoutSeconds));

            if (!resolution.IsReady || resolution.ChatClient is null)
            {
                return new(false, null, provider.Id, provider.Name, provider.DefaultModel, resolution.UnconfiguredReason ?? "AGENT_NOT_CONFIGURED");
            }

            return new(
                true,
                new ResolvedSessionClient(
                    resolution,
                    provider.Temperature ?? opts.Temperature,
                    provider.MaxOutputTokens ?? opts.MaxOutputTokens,
                    provider.ContextWindowTokens),
                provider.Id,
                provider.Name,
                resolution.Model,
                null);
        }

        var envResolution = chatClientFactory.Resolve();
        if (!envResolution.IsReady || envResolution.ChatClient is null)
        {
            return new(false, null, null, envResolution.Provider, envResolution.Model, envResolution.UnconfiguredReason ?? "AGENT_NOT_CONFIGURED");
        }

        return new(
            true,
            new ResolvedSessionClient(envResolution, opts.Temperature, opts.MaxOutputTokens),
            null,
            envResolution.Provider,
            envResolution.Model,
            null);
    }

    public async Task<ResolvedSessionClient> ResolveClientByOverrideAsync(
        Guid? providerId,
        string? model,
        CancellationToken ct)
    {
        var opts = optionsMonitor.CurrentValue;
        var hasDbProviders = await db.AgentProviders.AsNoTracking().AnyAsync(ct);

        if (hasDbProviders)
        {
            AgentProviderRecord provider;
            if (providerId.HasValue)
            {
                provider = await db.AgentProviders.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == providerId.Value, ct)
                    ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "节点指定的模型供应商不存在");
                if (!provider.IsEnabled)
                {
                    throw ApiException.Conflict("AGENT_PROVIDER_DISABLED", $"模型供应商“{provider.Name}”已停用");
                }
            }
            else
            {
                provider = await db.AgentProviders.AsNoTracking()
                    .Where(p => p.IsEnabled)
                    .OrderByDescending(p => p.IsDefault)
                    .ThenBy(p => p.SortOrder)
                    .ThenBy(p => p.Name)
                    .FirstOrDefaultAsync(ct)
                    ?? throw ApiException.Conflict("AGENT_NO_ENABLED_PROVIDER", MapUnconfiguredMessage("AGENT_NO_ENABLED_PROVIDER"));
            }

            var apiKey = UnprotectApiKeyOrThrow(provider.EncryptedApiKey);
            var targetModel = string.IsNullOrWhiteSpace(model) ? provider.DefaultModel : model.Trim();
            var allowedModels = ParseModels(provider.ModelsJson);
            if (allowedModels.Count > 0 && !allowedModels.Contains(targetModel, StringComparer.Ordinal))
            {
                throw ApiException.BadRequest("AGENT_MODEL_NOT_ALLOWED", $"模型“{targetModel}”不在供应商“{provider.Name}”的允许列表中");
            }

            var resolution = chatClientFactory.Resolve(new AgentClientDescriptor(
                Provider: provider.ProviderType,
                Model: targetModel,
                Endpoint: provider.Endpoint,
                ApiKey: apiKey,
                OrganizationId: provider.OrganizationId,
                RequestTimeoutSeconds: provider.RequestTimeoutSeconds ?? opts.RequestTimeoutSeconds));

            EnsureResolutionReady(resolution);
            return new ResolvedSessionClient(
                Resolution: resolution,
                Temperature: provider.Temperature ?? opts.Temperature,
                MaxOutputTokens: provider.MaxOutputTokens ?? opts.MaxOutputTokens,
                ContextWindowTokens: provider.ContextWindowTokens);
        }

        var envResolution = chatClientFactory.Resolve(model);
        EnsureResolutionReady(envResolution);
        return new ResolvedSessionClient(envResolution, opts.Temperature, opts.MaxOutputTokens);
    }

    public async Task<ResolvedEmbeddingClient> ResolveEmbeddingGeneratorAsync(
        Guid? providerId,
        string? embeddingModel,
        int? dimensions,
        CancellationToken ct)
    {
        var factory = embeddingClientFactory ?? chatClientFactory as IAgentEmbeddingGeneratorFactory
            ?? throw ApiException.Conflict("AGENT_EMBEDDING_NOT_SUPPORTED", "当前未注册向量生成客户端工厂");
        var opts = optionsMonitor.CurrentValue;
        var hasDbProviders = await db.AgentProviders.AsNoTracking().AnyAsync(ct);

        if (hasDbProviders)
        {
            AgentProviderRecord? provider;
            if (providerId.HasValue)
            {
                provider = await db.AgentProviders.AsNoTracking()
                    .FirstOrDefaultAsync(p => p.Id == providerId.Value, ct)
                    ?? throw ApiException.NotFound("AGENT_PROVIDER_NOT_FOUND", "知识库绑定的向量供应商不存在");
                if (!provider.IsEnabled)
                {
                    throw ApiException.Conflict("AGENT_PROVIDER_DISABLED", $"向量供应商“{provider.Name}”已停用");
                }
            }
            else
            {
                provider = await db.AgentProviders.AsNoTracking()
                    .Where(p => p.IsEnabled && p.ProviderType != AgentProviders.Anthropic)
                    .OrderByDescending(p => p.IsDefault)
                    .ThenBy(p => p.SortOrder)
                    .ThenBy(p => p.Name)
                    .FirstOrDefaultAsync(ct);

                if (provider is null)
                {
                    throw ApiException.Conflict(
                        "AGENT_EMBEDDING_NOT_SUPPORTED",
                        "当前没有支持向量生成的已启用模型供应商（请配置 OpenAI / 兼容网关 / Azure OpenAI / Google Gemini）");
                }
            }

            var apiKey = UnprotectApiKeyOrThrow(provider.EncryptedApiKey);
            var targetModel = string.IsNullOrWhiteSpace(embeddingModel)
                ? (string.Equals(provider.ProviderType, AgentProviders.GoogleGemini, StringComparison.OrdinalIgnoreCase)
                    ? "gemini-embedding-001"
                    : "text-embedding-3-small")
                : embeddingModel.Trim();

            var embRes = factory.ResolveEmbedding(
                new AgentClientDescriptor(
                    Provider: provider.ProviderType,
                    Model: targetModel,
                    Endpoint: provider.Endpoint,
                    ApiKey: apiKey,
                    OrganizationId: provider.OrganizationId,
                    RequestTimeoutSeconds: provider.RequestTimeoutSeconds ?? opts.RequestTimeoutSeconds),
                dimensions);

            if (!embRes.IsReady || embRes.EmbeddingGenerator is null)
            {
                var code = embRes.UnconfiguredReason ?? "AGENT_EMBEDDING_NOT_SUPPORTED";
                throw ApiException.Conflict(code, MapUnconfiguredMessage(code));
            }

            return new ResolvedEmbeddingClient(embRes, provider.Id, provider.Name);
        }

        var envEmb = factory.ResolveEmbedding(embeddingModel, dimensions);
        if (!envEmb.IsReady || envEmb.EmbeddingGenerator is null)
        {
            var code = envEmb.UnconfiguredReason ?? "AGENT_EMBEDDING_NOT_SUPPORTED";
            throw ApiException.Conflict(code, MapUnconfiguredMessage(code));
        }

        return new ResolvedEmbeddingClient(envEmb, null, envEmb.Provider);
    }

    public (bool IsAvailable, string? UnavailableCode) EvaluateSessionProviderAvailability(
        AgentSessionRecord session,
        IReadOnlyDictionary<Guid, AgentProviderRecord> providersById,
        AgentClientResolution? cachedEnvResolution)
    {
        if (!optionsMonitor.CurrentValue.Enabled)
        {
            return (false, "AGENT_FEATURE_DISABLED");
        }

        if (string.Equals(session.ProviderSource, AgentProviderSources.Database, StringComparison.Ordinal))
        {
            if (!session.ProviderId.HasValue
                || !providersById.TryGetValue(session.ProviderId.Value, out var provider))
            {
                return (false, "AGENT_SESSION_PROVIDER_DELETED");
            }

            if (!provider.IsEnabled)
            {
                return (false, "AGENT_SESSION_PROVIDER_DISABLED");
            }

            return (true, null);
        }

        var envRes = cachedEnvResolution ?? chatClientFactory.Resolve(session.ModelSnapshot);
        return envRes.IsReady
            ? (true, null)
            : (false, envRes.UnconfiguredReason ?? "AGENT_NOT_CONFIGURED");
    }

    public static List<string> ParseModels(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        return JsonSerializer.Deserialize<List<string>>(json, StorageJsonOptions) ?? [];
    }

    public static string? ExtractEndpointHost(string providerType, string? endpoint)
    {
        if (string.IsNullOrWhiteSpace(endpoint))
        {
            return OpenAICompatibleAgentChatClientFactory.DefaultEndpointHost(providerType);
        }

        return Uri.TryCreate(endpoint.Trim(), UriKind.Absolute, out var uri)
            ? uri.Host
            : null;
    }

    public static string MaskApiKey(string rawKey)
    {
        var trimmed = rawKey.Trim();
        if (trimmed.Length <= 4)
        {
            return "****";
        }

        if (trimmed.Length <= 8)
        {
            return $"****{trimmed[^2..]}";
        }

        return $"****{trimmed[^4..]}";
    }

    private string? UnprotectApiKeyOrThrow(string? encryptedApiKey)
    {
        if (string.IsNullOrWhiteSpace(encryptedApiKey))
        {
            return null;
        }

        try
        {
            return _apiKeyProtector.Unprotect(encryptedApiKey);
        }
        catch (CryptographicException)
        {
            throw ApiException.Conflict(
                "AGENT_API_KEY_DECRYPT_FAILED",
                "模型供应商密钥解密失败（可能因密钥环变更），请在模型供应商管理中重新保存 API Key");
        }
    }

    private async Task PersistWithDefaultGuardAsync(
        bool clearExistingDefaults,
        Guid? excludeProviderId,
        Action applyChanges,
        CancellationToken ct)
    {
        if (clearExistingDefaults && db.Database.IsRelational())
        {
            await using var tx = await db.Database.BeginTransactionAsync(ct);
            await ClearExistingDefaultsAsync(excludeProviderId, ct);
            await db.SaveChangesAsync(ct);

            applyChanges();
            await db.SaveChangesAsync(ct);
            await tx.CommitAsync(ct);
            return;
        }

        if (clearExistingDefaults)
        {
            await ClearExistingDefaultsAsync(excludeProviderId, ct);
        }

        applyChanges();
        await db.SaveChangesAsync(ct);
    }

    private async Task ClearExistingDefaultsAsync(Guid? excludeProviderId, CancellationToken ct)
    {
        var query = db.AgentProviders.Where(p => p.IsDefault);
        if (excludeProviderId.HasValue)
        {
            query = query.Where(p => p.Id != excludeProviderId.Value);
        }

        var existingDefaults = await query.ToListAsync(ct);
        var nowUtc = clock.GetUtcNow().UtcDateTime;
        foreach (var row in existingDefaults)
        {
            row.IsDefault = false;
            row.UpdatedAtUtc = nowUtc;
            row.RowVersion = Guid.NewGuid();
        }
    }

    private sealed record ValidatedProviderPayload(
        string Name,
        string ProviderType,
        Uri? ResolvedEndpoint,
        string? NormalizedEndpoint,
        string? EndpointHost,
        List<string> Models,
        string DefaultModel);

    private async Task<ValidatedProviderPayload> ValidatePayloadAsync(
        Guid? excludeId,
        string? name,
        string? providerType,
        string? rawEndpoint,
        IReadOnlyList<string>? models,
        string? defaultModel,
        int? requestTimeoutSeconds,
        double? temperature,
        int? maxOutputTokens,
        int? contextWindowTokens,
        bool isEnabled,
        bool isDefault,
        CancellationToken ct)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 100)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "供应商名称长度需在 1 到 100 个字符之间",
                new Dictionary<string, string[]> { ["name"] = ["供应商名称不能为空且不超过 100 个字符"] });
        }

        var existingNames = await db.AgentProviders.AsNoTracking()
            .Where(p => !excludeId.HasValue || p.Id != excludeId.Value)
            .Select(p => p.Name)
            .ToListAsync(ct);
        var duplicateExists = existingNames.Any(n => string.Equals(n, trimmedName, StringComparison.OrdinalIgnoreCase));
        if (duplicateExists)
        {
            throw ApiException.Conflict("AGENT_PROVIDER_NAME_EXISTS", $"已存在名为“{trimmedName}”的模型供应商");
        }

        var trimmedType = providerType?.Trim() ?? string.Empty;
        if (!AgentProviders.All.Contains(trimmedType))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "不支持的模型供应商类型",
                new Dictionary<string, string[]> { ["providerType"] = ["仅支持 OpenAI、AzureOpenAI、OpenAICompatible、Anthropic、GoogleGemini"] });
        }

        var canonicalType = OpenAICompatibleAgentChatClientFactory.NormalizeProvider(trimmedType);
        var allowPrivate = optionsMonitor.CurrentValue.AllowPrivateNetworkProviderEndpoints;

        if (!OpenAICompatibleAgentChatClientFactory.TryValidateEndpoint(
                canonicalType,
                rawEndpoint,
                allowPrivate,
                out var resolvedUri,
                out var endpointError))
        {
            var code = endpointError ?? "AGENT_ENDPOINT_INVALID";
            throw ApiException.BadRequest(code, MapUnconfiguredMessage(code),
                new Dictionary<string, string[]> { ["endpoint"] = [MapUnconfiguredMessage(code)] });
        }

        if (resolvedUri is not null && !resolvedUri.IsLoopback && IPAddress.TryParse(resolvedUri.Host, out var ipAddr))
        {
            if (!McpEndpointSecurityValidator.IsAddressAllowed(ipAddr, allowPrivate))
            {
                throw ApiException.BadRequest("AGENT_ENDPOINT_BLOCKED", MapUnconfiguredMessage("AGENT_ENDPOINT_BLOCKED"),
                    new Dictionary<string, string[]> { ["endpoint"] = [MapUnconfiguredMessage("AGENT_ENDPOINT_BLOCKED")] });
            }
        }

        var normalizedModels = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (models is not null)
        {
            foreach (var raw in models)
            {
                var trimmed = raw?.Trim();
                if (string.IsNullOrWhiteSpace(trimmed))
                {
                    continue;
                }

                if (trimmed.Length > 128)
                {
                    throw ApiException.BadRequest("VALIDATION_ERROR", $"模型名称“{trimmed[..32]}...”不能超过 128 个字符",
                        new Dictionary<string, string[]> { ["models"] = ["单个模型名称不能超过 128 个字符"] });
                }

                if (seen.Add(trimmed))
                {
                    normalizedModels.Add(trimmed);
                }
            }
        }

        if (normalizedModels.Count is < 1 or > 50)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "至少配置 1 个模型，最多配置 50 个模型",
                new Dictionary<string, string[]> { ["models"] = ["请配置 1 到 50 个有效模型名称"] });
        }

        var trimmedDefaultModel = defaultModel?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedDefaultModel) || !seen.Contains(trimmedDefaultModel))
        {
            throw ApiException.BadRequest("AGENT_MODEL_NOT_ALLOWED", "默认模型必须包含在当前供应商的模型列表中",
                new Dictionary<string, string[]> { ["defaultModel"] = ["默认模型必须属于已配置的模型列表"] });
        }

        if (isDefault && !isEnabled)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "默认供应商必须处于启用状态",
                new Dictionary<string, string[]> { ["isDefault"] = ["已停用的供应商不能设为默认"] });
        }

        if (requestTimeoutSeconds is < 10 or > 600)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "超时时间必须在 10 到 600 秒之间",
                new Dictionary<string, string[]> { ["requestTimeoutSeconds"] = ["超时时间必须在 10 到 600 秒之间"] });
        }

        if (temperature is < 0.0 or > 2.0)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "采样温度必须在 0.0 到 2.0 之间",
                new Dictionary<string, string[]> { ["temperature"] = ["采样温度必须在 0.0 到 2.0 之间"] });
        }

        if (maxOutputTokens is < 128 or > 32768)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "最大输出 Token 数必须在 128 到 32768 之间",
                new Dictionary<string, string[]> { ["maxOutputTokens"] = ["最大输出 Token 数必须在 128 到 32768 之间"] });
        }

        if (contextWindowTokens is < 4096 or > 2000000)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "模型上下文窗口大小必须在 4096 到 2000000 Token 之间",
                new Dictionary<string, string[]> { ["contextWindowTokens"] = ["模型上下文窗口大小必须在 4096 到 2000000 Token 之间"] });
        }

        var normalizedEndpoint = resolvedUri?.AbsoluteUri;
        var host = resolvedUri?.Host ?? OpenAICompatibleAgentChatClientFactory.DefaultEndpointHost(canonicalType);

        return new ValidatedProviderPayload(
            Name: trimmedName,
            ProviderType: canonicalType,
            ResolvedEndpoint: resolvedUri,
            NormalizedEndpoint: normalizedEndpoint,
            EndpointHost: host,
            Models: normalizedModels,
            DefaultModel: trimmedDefaultModel);
    }

    private static void EnsureResolutionReady(AgentClientResolution resolution)
    {
        if (resolution.IsReady && resolution.ChatClient is not null)
        {
            return;
        }

        var code = resolution.UnconfiguredReason ?? "AGENT_NOT_CONFIGURED";
        throw ApiException.Conflict(code, MapUnconfiguredMessage(code));
    }

    private static string MapUnconfiguredMessage(string code) => code switch
    {
        "AGENT_FEATURE_DISABLED" => "智能运维助手已在配置中关闭（Agents:Enabled = false）",
        "AGENT_ENDPOINT_REQUIRED" => "尚未配置模型网关地址",
        "AGENT_ENDPOINT_INVALID" => "模型网关地址格式无效",
        "AGENT_ENDPOINT_HTTPS_REQUIRED" => "非本地回环网关地址必须使用 HTTPS 协议",
        "AGENT_ENDPOINT_BLOCKED" => "该网关地址被安全策略拦截（禁止访问云元数据、链路本地或未授权内网地址）",
        "AGENT_API_KEY_MISSING" => "尚未配置模型 API Key",
        "AGENT_NO_ENABLED_PROVIDER" => "当前没有已启用的模型供应商，请先在模型供应商管理中启用或新增配置",
        "AGENT_EMBEDDING_NOT_SUPPORTED" => "当前模型供应商不支持 Embedding 向量生成（Anthropic 原生协议不含向量接口，请选用 OpenAI / 兼容网关 / Azure OpenAI / Google Gemini）",
        _ => "智能运维助手模型配置未就绪"
    };

    private static AgentProviderDto MapDto(AgentProviderRecord p) => new(
        Id: p.Id,
        Name: p.Name,
        ProviderType: p.ProviderType,
        Endpoint: p.Endpoint,
        EndpointHost: ExtractEndpointHost(p.ProviderType, p.Endpoint),
        HasApiKey: !string.IsNullOrEmpty(p.EncryptedApiKey),
        ApiKeyMask: p.ApiKeyMask,
        OrganizationId: p.OrganizationId,
        Models: ParseModels(p.ModelsJson),
        DefaultModel: p.DefaultModel,
        RequestTimeoutSeconds: p.RequestTimeoutSeconds,
        Temperature: p.Temperature,
        MaxOutputTokens: p.MaxOutputTokens,
        ContextWindowTokens: p.ContextWindowTokens,
        IsEnabled: p.IsEnabled,
        IsDefault: p.IsDefault,
        SortOrder: p.SortOrder,
        CreatedAtUtc: p.CreatedAtUtc,
        UpdatedAtUtc: p.UpdatedAtUtc,
        RowVersion: p.RowVersion.ToString("D"));

    private static Uri BuildModelsDiscoveryUri(string canonicalType, Uri? resolvedUri)
    {
        if (canonicalType == AgentProviders.Anthropic)
        {
            var baseUrl = resolvedUri is null
                ? "https://api.anthropic.com"
                : OpenAICompatibleAgentChatClientFactory.NormalizeAnthropicBaseUrl(resolvedUri);
            return new Uri($"{baseUrl.TrimEnd('/')}/v1/models");
        }

        if (canonicalType == AgentProviders.GoogleGemini)
        {
            var baseUrl = resolvedUri is null
                ? "https://generativelanguage.googleapis.com"
                : OpenAICompatibleAgentChatClientFactory.NormalizeGeminiBaseUrl(resolvedUri);
            return new Uri($"{baseUrl.TrimEnd('/')}/v1beta/models");
        }

        var baseUri = BuildModelsBaseUri(resolvedUri);
        return new Uri(baseUri, "models");
    }

    private static Uri BuildModelsBaseUri(Uri? resolvedUri)
    {
        if (resolvedUri is null)
        {
            return new Uri("https://api.openai.com/v1/");
        }

        if (resolvedUri.AbsoluteUri.EndsWith('/'))
        {
            return resolvedUri;
        }

        return new Uri($"{resolvedUri.AbsoluteUri}/");
    }

    private static async Task<List<string>> ParseDiscoveredModelsAsync(string canonicalType, HttpContent content, CancellationToken ct)
    {
        await using var stream = await content.ReadAsStreamAsync(ct);
        using var doc = await JsonDocument.ParseAsync(stream, cancellationToken: ct);

        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new JsonException("Expected JSON object response from models discovery endpoint.");
        }

        var seen = new HashSet<string>(StringComparer.Ordinal);
        var models = new List<string>();

        if (canonicalType == AgentProviders.GoogleGemini
            && doc.RootElement.TryGetProperty("models", out var geminiArray)
            && geminiArray.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in geminiArray.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object
                    || !item.TryGetProperty("name", out var nameElement)
                    || nameElement.ValueKind != JsonValueKind.String)
                {
                    continue;
                }

                var rawName = nameElement.GetString()?.Trim();
                if (string.IsNullOrWhiteSpace(rawName))
                {
                    continue;
                }

                var id = rawName.StartsWith("models/", StringComparison.OrdinalIgnoreCase)
                    ? rawName["models/".Length..]
                    : rawName;

                if (string.IsNullOrWhiteSpace(id) || id.Length > 128)
                {
                    continue;
                }

                if (seen.Add(id))
                {
                    models.Add(id);
                    if (models.Count >= MaxDiscoveredModels)
                    {
                        break;
                    }
                }
            }

            models.Sort(StringComparer.OrdinalIgnoreCase);
            return models;
        }

        if (!doc.RootElement.TryGetProperty("data", out var dataElement)
            || dataElement.ValueKind != JsonValueKind.Array)
        {
            throw new JsonException("Expected JSON object with a 'data' or 'models' array.");
        }

        foreach (var item in dataElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("id", out var idElement)
                || idElement.ValueKind != JsonValueKind.String)
            {
                continue;
            }

            var id = idElement.GetString()?.Trim();
            if (string.IsNullOrWhiteSpace(id) || id.Length > 128)
            {
                continue;
            }

            if (seen.Add(id))
            {
                models.Add(id);
                if (models.Count >= MaxDiscoveredModels)
                {
                    break;
                }
            }
        }

        models.Sort(StringComparer.OrdinalIgnoreCase);
        return models;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Agent provider connectivity test failed for provider {ProviderId}, model {Model} (TraceId: {TraceId})")]
    private static partial void LogProviderTestFailed(ILogger logger, Exception ex, Guid providerId, string model, string traceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Agent provider model discovery failed for type {ProviderType}, host {EndpointHost} (TraceId: {TraceId})")]
    private static partial void LogModelDiscoveryFailed(ILogger logger, Exception ex, string providerType, string endpointHost, string traceId);
}
