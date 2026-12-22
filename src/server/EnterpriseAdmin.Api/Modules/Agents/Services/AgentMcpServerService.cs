using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Mcp;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Agents.Dtos;
using EnterpriseAdmin.Api.Modules.Agents.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

public sealed class LoadedMcpToolSession : IAsyncDisposable
{
    private readonly List<McpServerConnection> _connections;

    public LoadedMcpToolSession(
        List<McpServerConnection> connections,
        List<AgentToolDescriptor> tools,
        List<string> warnings)
    {
        _connections = connections;
        Tools = tools;
        Warnings = warnings;
    }

    public IReadOnlyList<AgentToolDescriptor> Tools { get; }
    public IReadOnlyList<string> Warnings { get; }

    public async ValueTask DisposeAsync()
    {
        foreach (var connection in _connections)
        {
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }
}

public sealed partial class AgentMcpServerService(
    AppDbContext db,
    IAuthorizationScopeService authScope,
    IMcpClientConnector connector,
    IDataProtectionProvider dataProtectionProvider,
    IOptionsMonitor<AgentProviderOptions> optionsMonitor,
    ILogger<AgentMcpServerService> logger,
    TimeProvider clock)
{
    public const string AuthSecretProtectionPurpose = "EnterpriseAdmin.Agents.McpSecret.v1";

    private static readonly JsonSerializerOptions StorageJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    private readonly IDataProtector _secretProtector =
        dataProtectionProvider.CreateProtector(AuthSecretProtectionPurpose);

    public async Task<IReadOnlyList<AgentMcpServerDto>> ListAsync(Guid userId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);

        var rows = await db.AgentMcpServers.AsNoTracking()
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        return rows.Select(MapDto).ToList();
    }

    public async Task<AgentMcpServerDto> CreateAsync(
        Guid userId,
        CreateAgentMcpServerRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var validated = await ValidatePayloadAsync(
            excludeId: null,
            name: request.Name,
            slug: request.Slug,
            transportType: request.TransportType,
            rawEndpoint: request.Endpoint,
            authType: request.AuthType,
            authHeaderName: request.AuthHeaderName,
            allowedTools: request.AllowedTools,
            readOnlyTools: request.ReadOnlyTools,
            requiredPermission: request.RequiredPermission,
            timeoutSeconds: request.TimeoutSeconds,
            ct);

        var rawSecret = string.IsNullOrWhiteSpace(request.AuthSecret) ? null : request.AuthSecret.Trim();
        if (validated.AuthType != McpAuthTypes.None && rawSecret is null)
        {
            throw ApiException.BadRequest("AGENT_MCP_SECRET_REQUIRED", "当前认证方式必须提供认证密钥",
                new Dictionary<string, string[]> { ["authSecret"] = ["请输入有效的认证 Token / API Key"] });
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        var entity = new AgentMcpServerRecord
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(nowUtc, TimeSpan.Zero)),
            Name = validated.Name,
            Slug = validated.Slug,
            Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim(),
            TransportType = validated.TransportType,
            Endpoint = validated.NormalizedEndpoint,
            AuthType = validated.AuthType,
            AuthHeaderName = validated.AuthHeaderName,
            EncryptedAuthSecret = rawSecret is null ? null : _secretProtector.Protect(rawSecret),
            AuthSecretMask = rawSecret is null ? null : AgentProviderService.MaskApiKey(rawSecret),
            AllowedToolsJson = JsonSerializer.Serialize(validated.AllowedTools, StorageJsonOptions),
            ReadOnlyToolsJson = JsonSerializer.Serialize(validated.ReadOnlyTools, StorageJsonOptions),
            RequireApprovalForAllTools = request.RequireApprovalForAllTools,
            RequiredPermission = validated.RequiredPermission,
            TimeoutSeconds = validated.TimeoutSeconds,
            IsEnabled = request.IsEnabled,
            SortOrder = request.SortOrder,
            CreatedAtUtc = nowUtc,
            UpdatedAtUtc = nowUtc,
            RowVersion = Guid.NewGuid()
        };

        db.AgentMcpServers.Add(entity);

        await db.SaveChangesAsync(ct);
        connector.InvalidateCache($"{entity.Id:D}:");
        return MapDto(entity);
    }

    public async Task<AgentMcpServerDto> UpdateAsync(
        Guid userId,
        Guid serverId,
        UpdateAgentMcpServerRequest request,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentMcpServers.FirstOrDefaultAsync(x => x.Id == serverId, ct)
            ?? throw ApiException.NotFound("AGENT_MCP_NOT_FOUND", "MCP 工具服务配置不存在");

        entity.CheckVersion(request.RowVersion);

        var validated = await ValidatePayloadAsync(
            excludeId: serverId,
            name: request.Name,
            slug: request.Slug,
            transportType: request.TransportType,
            rawEndpoint: request.Endpoint,
            authType: request.AuthType,
            authHeaderName: request.AuthHeaderName,
            allowedTools: request.AllowedTools,
            readOnlyTools: request.ReadOnlyTools,
            requiredPermission: request.RequiredPermission,
            timeoutSeconds: request.TimeoutSeconds,
            ct);

        var newSecret = string.IsNullOrWhiteSpace(request.AuthSecret) ? null : request.AuthSecret.Trim();
        var nextEncrypted = entity.EncryptedAuthSecret;
        var nextMask = entity.AuthSecretMask;

        if (validated.AuthType == McpAuthTypes.None)
        {
            nextEncrypted = null;
            nextMask = null;
        }
        else if (newSecret is not null)
        {
            nextEncrypted = _secretProtector.Protect(newSecret);
            nextMask = AgentProviderService.MaskApiKey(newSecret);
        }
        else if (request.ClearAuthSecret || nextEncrypted is null)
        {
            throw ApiException.BadRequest("AGENT_MCP_SECRET_REQUIRED", "当前认证方式必须提供认证密钥",
                new Dictionary<string, string[]> { ["authSecret"] = ["请输入有效的认证 Token / API Key"] });
        }

        var nowUtc = clock.GetUtcNow().UtcDateTime;
        entity.Name = validated.Name;
        entity.Slug = validated.Slug;
        entity.Description = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();
        entity.TransportType = validated.TransportType;
        entity.Endpoint = validated.NormalizedEndpoint;
        entity.AuthType = validated.AuthType;
        entity.AuthHeaderName = validated.AuthHeaderName;
        entity.EncryptedAuthSecret = nextEncrypted;
        entity.AuthSecretMask = nextMask;
        entity.AllowedToolsJson = JsonSerializer.Serialize(validated.AllowedTools, StorageJsonOptions);
        entity.ReadOnlyToolsJson = JsonSerializer.Serialize(validated.ReadOnlyTools, StorageJsonOptions);
        entity.RequireApprovalForAllTools = request.RequireApprovalForAllTools;
        entity.RequiredPermission = validated.RequiredPermission;
        entity.TimeoutSeconds = validated.TimeoutSeconds;
        entity.IsEnabled = request.IsEnabled;
        entity.SortOrder = request.SortOrder;
        entity.UpdatedAtUtc = nowUtc;
        entity.RowVersion = Guid.NewGuid();

        await db.SaveChangesAsync(ct);
        connector.InvalidateCache($"{entity.Id:D}:");
        return MapDto(entity);
    }

    public async Task DeleteAsync(Guid userId, Guid serverId, string traceId, CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        _ = traceId;
        var entity = await db.AgentMcpServers.FirstOrDefaultAsync(x => x.Id == serverId, ct)
            ?? throw ApiException.NotFound("AGENT_MCP_NOT_FOUND", "MCP 工具服务配置不存在");

        db.AgentMcpServers.Remove(entity);

        await db.SaveChangesAsync(ct);
        connector.InvalidateCache($"{entity.Id:D}:");
    }

    public async Task<TestAgentMcpServerResponseDto> TestAndSyncAsync(
        Guid userId,
        Guid serverId,
        string traceId,
        CancellationToken ct)
    {
        await authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(userId, AgentsModule.Manage), ct);
        var entity = await db.AgentMcpServers.FirstOrDefaultAsync(x => x.Id == serverId, ct)
            ?? throw ApiException.NotFound("AGENT_MCP_NOT_FOUND", "MCP 工具服务配置不存在");

        var allowPrivate = optionsMonitor.CurrentValue.AllowPrivateNetworkMcpEndpoints;
        if (!McpEndpointSecurityValidator.TryValidateEndpointFormat(entity.Endpoint, allowPrivate, out var endpointUri, out var formatErr))
        {
            var code = formatErr ?? "AGENT_MCP_ENDPOINT_BLOCKED";
            return new TestAgentMcpServerResponseDto(false, TryExtractHost(entity.Endpoint), 0, 0, [], MapErrorMessage(code), code);
        }

        var secret = UnprotectSecretOrThrow(entity.EncryptedAuthSecret);
        var sw = Stopwatch.StartNew();

        try
        {
            await using var conn = await connector.ConnectAndListToolsAsync(
                new McpServerConnectionSpec(
                    Name: entity.Name,
                    Slug: entity.Slug,
                    TransportType: entity.TransportType,
                    Endpoint: endpointUri!,
                    AuthType: entity.AuthType,
                    AuthHeaderName: entity.AuthHeaderName,
                    AuthSecret: secret,
                    TimeoutSeconds: entity.TimeoutSeconds,
                    AllowPrivateNetwork: allowPrivate),
                ct);
            sw.Stop();

            var discovered = conn.Tools
                .Select(t => new AgentMcpDiscoveredToolDto(
                    RawName: t.Name,
                    NamespacedName: McpEndpointSecurityValidator.BuildNamespacedToolName(entity.Slug, t.Name),
                    Description: t.Description ?? string.Empty))
                .OrderBy(t => t.RawName, StringComparer.Ordinal)
                .ToList();

            var nowUtc = clock.GetUtcNow().UtcDateTime;
            entity.LastDiscoveredToolsJson = JsonSerializer.Serialize(discovered, StorageJsonOptions);
            entity.LastSyncedAtUtc = nowUtc;
            entity.UpdatedAtUtc = nowUtc;
            entity.RowVersion = Guid.NewGuid();

            await db.SaveChangesAsync(ct);
            connector.InvalidateCache($"{entity.Id:D}:");

            return new TestAgentMcpServerResponseDto(
                Succeeded: true,
                EndpointHost: endpointUri!.Host,
                LatencyMs: sw.ElapsedMilliseconds,
                ToolCount: discovered.Count,
                Tools: discovered,
                Message: $"连接成功，已同步发现 {discovered.Count} 个 MCP 工具",
                ErrorCode: null);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            sw.Stop();
            LogMcpTestFailed(logger, ex, entity.Id, entity.Slug, traceId);

            const string errorCode = "AGENT_MCP_TEST_FAILED";

            return new TestAgentMcpServerResponseDto(
                Succeeded: false,
                EndpointHost: endpointUri!.Host,
                LatencyMs: sw.ElapsedMilliseconds,
                ToolCount: 0,
                Tools: [],
                Message: "MCP 服务连接或工具发现失败，请检查地址、传输协议与认证凭据",
                ErrorCode: errorCode);
        }
    }

    public async Task<(int EnabledCount, List<AgentToolInfoDto> CachedTools)> GetCatalogSummaryForUserAsync(
        IAgentUserContext userContext,
        bool globalRequireApproval,
        CancellationToken ct,
        IReadOnlySet<Guid>? allowedServerIds = null)
    {
        if (allowedServerIds is { Count: 0 })
        {
            var totalEnabled = await db.AgentMcpServers.AsNoTracking().CountAsync(x => x.IsEnabled, ct);
            return (totalEnabled, []);
        }

        var enabledServers = await db.AgentMcpServers.AsNoTracking()
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        var tools = new List<AgentToolInfoDto>();
        foreach (var server in enabledServers)
        {
            if (allowedServerIds is not null && !allowedServerIds.Contains(server.Id))
            {
                continue;
            }

            if (!IsUserAuthorizedForServer(userContext, server))
            {
                continue;
            }

            var allowedSet = ParseStringSet(server.AllowedToolsJson);
            var readOnlySet = ParseStringSet(server.ReadOnlyToolsJson);
            var discovered = ParseDiscoveredTools(server.LastDiscoveredToolsJson);

            foreach (var item in discovered)
            {
                if (allowedSet.Count > 0 && !allowedSet.Contains(item.RawName))
                {
                    continue;
                }

                var requiresApproval = RequiresApproval(server, item.RawName, readOnlySet, globalRequireApproval);
                tools.Add(new AgentToolInfoDto(
                    Name: item.NamespacedName,
                    Description: item.Description,
                    RequiredPermission: server.RequiredPermission,
                    RequiresApproval: requiresApproval,
                    Category: $"mcp:{server.Name}",
                    Source: $"mcp:{server.Slug}"));
            }
        }

        return (enabledServers.Count, tools);
    }

    public async Task<LoadedMcpToolSession> LoadRuntimeToolsAsync(
        IAgentUserContext userContext,
        bool globalRequireApproval,
        CancellationToken ct,
        IReadOnlySet<Guid>? allowedServerIds = null)
    {
        if (allowedServerIds is { Count: 0 })
        {
            return new LoadedMcpToolSession([], [], []);
        }

        var enabledServers = await db.AgentMcpServers.AsNoTracking()
            .Where(x => x.IsEnabled)
            .OrderBy(x => x.SortOrder)
            .ThenBy(x => x.Name)
            .ToListAsync(ct);

        var connections = new List<McpServerConnection>();
        var descriptors = new List<AgentToolDescriptor>();
        var warnings = new List<string>();
        var allowPrivate = optionsMonitor.CurrentValue.AllowPrivateNetworkMcpEndpoints;

        foreach (var server in enabledServers)
        {
            if (allowedServerIds is not null && !allowedServerIds.Contains(server.Id))
            {
                continue;
            }

            if (!IsUserAuthorizedForServer(userContext, server))
            {
                continue;
            }

            if (!McpEndpointSecurityValidator.TryValidateEndpointFormat(server.Endpoint, allowPrivate, out var endpointUri, out var err))
            {
                warnings.Add($"MCP 服务“{server.Name}”地址被安全策略阻断（{err}），已跳过。");
                continue;
            }

            string? secret;
            try
            {
                secret = UnprotectSecretOrThrow(server.EncryptedAuthSecret);
            }
            catch (ApiException)
            {
                warnings.Add($"MCP 服务“{server.Name}”认证密钥解密失败，请在管理页重新保存，本次已跳过。");
                continue;
            }

            try
            {
                var cacheKey = $"{server.Id:D}:{server.RowVersion:D}";
                var conn = await connector.GetOrConnectCachedAsync(
                    cacheKey,
                    new McpServerConnectionSpec(
                        Name: server.Name,
                        Slug: server.Slug,
                        TransportType: server.TransportType,
                        Endpoint: endpointUri!,
                        AuthType: server.AuthType,
                        AuthHeaderName: server.AuthHeaderName,
                        AuthSecret: secret,
                        TimeoutSeconds: server.TimeoutSeconds,
                        AllowPrivateNetwork: allowPrivate),
                    ct);
                connections.Add(conn);

                var allowedSet = ParseStringSet(server.AllowedToolsJson);
                var readOnlySet = ParseStringSet(server.ReadOnlyToolsJson);

                foreach (var mcpTool in conn.Tools)
                {
                    if (allowedSet.Count > 0 && !allowedSet.Contains(mcpTool.Name))
                    {
                        continue;
                    }

                    var namespaced = DefaultMcpClientConnector.WrapWithNamespace(server.Slug, mcpTool);
                    var requiresApproval = RequiresApproval(server, mcpTool.Name, readOnlySet, globalRequireApproval);
                    AITool finalTool = requiresApproval
                        ? EnterpriseAgentFactory.WrapWriteTool(namespaced, requireHumanApproval: true)
                        : namespaced;

                    descriptors.Add(new AgentToolDescriptor(
                        Tool: finalTool,
                        Metadata: new AgentToolMetadata(
                            Name: namespaced.Name,
                            Description: mcpTool.Description ?? string.Empty,
                            RequiredPermission: server.RequiredPermission,
                            RequiresApproval: requiresApproval,
                            Category: $"mcp:{server.Name}")));
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                foreach (var c in connections)
                {
                    await c.DisposeAsync();
                }
                throw;
            }
            catch (Exception ex)
            {
                LogMcpRuntimeLoadFailed(logger, ex, server.Id, server.Slug);
                warnings.Add($"外部 MCP 服务“{server.Name}”连接失败，本次对话已跳过其工具。");
            }
        }

        return new LoadedMcpToolSession(connections, descriptors, warnings);
    }

    private static bool IsUserAuthorizedForServer(IAgentUserContext userContext, AgentMcpServerRecord server) =>
        string.IsNullOrWhiteSpace(server.RequiredPermission)
        || userContext.HasPermission(server.RequiredPermission);

    private static bool RequiresApproval(
        AgentMcpServerRecord server,
        string rawToolName,
        HashSet<string> readOnlyTools,
        bool globalRequireApproval)
    {
        if (!globalRequireApproval)
        {
            return false;
        }

        if (!server.RequireApprovalForAllTools)
        {
            return false;
        }

        return !readOnlyTools.Contains(rawToolName);
    }

    private string? UnprotectSecretOrThrow(string? encryptedSecret)
    {
        if (string.IsNullOrWhiteSpace(encryptedSecret))
        {
            return null;
        }

        try
        {
            return _secretProtector.Unprotect(encryptedSecret);
        }
        catch (CryptographicException)
        {
            throw ApiException.Conflict(
                "AGENT_MCP_SECRET_DECRYPT_FAILED",
                "MCP 服务认证密钥解密失败，请在 MCP 工具服务管理中重新保存密钥");
        }
    }

    private sealed record ValidatedMcpPayload(
        string Name,
        string Slug,
        string TransportType,
        Uri EndpointUri,
        string NormalizedEndpoint,
        string AuthType,
        string? AuthHeaderName,
        List<string> AllowedTools,
        List<string> ReadOnlyTools,
        string? RequiredPermission,
        int TimeoutSeconds);

    private async Task<ValidatedMcpPayload> ValidatePayloadAsync(
        Guid? excludeId,
        string? name,
        string? slug,
        string? transportType,
        string? rawEndpoint,
        string? authType,
        string? authHeaderName,
        IReadOnlyList<string>? allowedTools,
        IReadOnlyList<string>? readOnlyTools,
        string? requiredPermission,
        int timeoutSeconds,
        CancellationToken ct)
    {
        var trimmedName = name?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedName) || trimmedName.Length > 100)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "MCP 服务名称长度需在 1 到 100 个字符之间",
                new Dictionary<string, string[]> { ["name"] = ["请输入 1 到 100 个字符的名称"] });
        }

        var trimmedSlug = slug?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!McpEndpointSecurityValidator.IsValidSlug(trimmedSlug))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "工具前缀标识仅允许小写字母、数字、下划线或连字符（2-48 位）",
                new Dictionary<string, string[]> { ["slug"] = ["仅允许 2-48 位小写字母、数字、_ 或 -，且以字母或数字开头"] });
        }

        var existingRows = await db.AgentMcpServers.AsNoTracking()
            .Where(x => !excludeId.HasValue || x.Id != excludeId.Value)
            .Select(x => new { x.Name, x.Slug })
            .ToListAsync(ct);

        if (existingRows.Any(x => string.Equals(x.Name, trimmedName, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_MCP_NAME_EXISTS", $"已存在名为“{trimmedName}”的 MCP 工具服务");
        }

        if (existingRows.Any(x => string.Equals(x.Slug, trimmedSlug, StringComparison.OrdinalIgnoreCase)))
        {
            throw ApiException.Conflict("AGENT_MCP_SLUG_EXISTS", $"已存在标识为“{trimmedSlug}”的 MCP 工具服务");
        }

        var trimmedTransport = transportType?.Trim() ?? string.Empty;
        if (!McpTransportTypes.All.Contains(trimmedTransport))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "仅支持 StreamableHttp 或 Sse 远程传输协议",
                new Dictionary<string, string[]> { ["transportType"] = ["仅支持 StreamableHttp 或 Sse"] });
        }

        var allowPrivate = optionsMonitor.CurrentValue.AllowPrivateNetworkMcpEndpoints;
        if (!McpEndpointSecurityValidator.TryValidateEndpointFormat(rawEndpoint, allowPrivate, out var endpointUri, out var endpointErr))
        {
            var code = endpointErr ?? "AGENT_MCP_ENDPOINT_INVALID";
            throw ApiException.BadRequest(code, MapErrorMessage(code),
                new Dictionary<string, string[]> { ["endpoint"] = [MapErrorMessage(code)] });
        }

        var trimmedAuthType = authType?.Trim() ?? string.Empty;
        if (!McpAuthTypes.All.Contains(trimmedAuthType))
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "不支持的 MCP 认证方式",
                new Dictionary<string, string[]> { ["authType"] = ["仅支持 None、Bearer、ApiKeyHeader"] });
        }

        var canonicalAuthType = McpAuthTypes.Normalize(trimmedAuthType);
        string? normalizedHeaderName = null;
        if (canonicalAuthType == McpAuthTypes.ApiKeyHeader)
        {
            if (!McpEndpointSecurityValidator.IsValidAuthHeaderName(authHeaderName))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", "自定义认证请求头名称无效或属于受保护保留头",
                    new Dictionary<string, string[]> { ["authHeaderName"] = ["请输入合法的自定义 Header 名称（如 X-API-Key）"] });
            }

            normalizedHeaderName = authHeaderName!.Trim();
        }

        string? normalizedPermission = null;
        if (!string.IsNullOrWhiteSpace(requiredPermission))
        {
            var candidatePerm = requiredPermission.Trim();
            if (!PermissionCatalog.AllCodes.Contains(candidatePerm))
            {
                throw ApiException.BadRequest("VALIDATION_ERROR", $"权限码“{candidatePerm}”未在系统权限目录中注册",
                    new Dictionary<string, string[]> { ["requiredPermission"] = ["请选择已注册的系统权限码或留空"] });
            }

            normalizedPermission = candidatePerm;
        }

        if (timeoutSeconds is < 5 or > 120)
        {
            throw ApiException.BadRequest("VALIDATION_ERROR", "MCP 请求超时时间必须在 5 到 120 秒之间",
                new Dictionary<string, string[]> { ["timeoutSeconds"] = ["超时时间必须在 5 到 120 秒之间"] });
        }

        return new ValidatedMcpPayload(
            Name: trimmedName,
            Slug: trimmedSlug,
            TransportType: McpTransportTypes.Normalize(trimmedTransport),
            EndpointUri: endpointUri!,
            NormalizedEndpoint: endpointUri!.AbsoluteUri,
            AuthType: canonicalAuthType,
            AuthHeaderName: normalizedHeaderName,
            AllowedTools: NormalizeToolNameList(allowedTools),
            ReadOnlyTools: NormalizeToolNameList(readOnlyTools),
            RequiredPermission: normalizedPermission,
            TimeoutSeconds: timeoutSeconds);
    }

    private static List<string> NormalizeToolNameList(IReadOnlyList<string>? items)
    {
        if (items is null || items.Count == 0)
        {
            return [];
        }

        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var raw in items)
        {
            var trimmed = raw?.Trim();
            if (!string.IsNullOrWhiteSpace(trimmed) && trimmed.Length <= 128 && seen.Add(trimmed))
            {
                list.Add(trimmed);
            }
        }

        return list;
    }

    private static HashSet<string> ParseStringSet(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new HashSet<string>(StringComparer.Ordinal);
        }

        var list = JsonSerializer.Deserialize<List<string>>(json, StorageJsonOptions) ?? [];
        return new HashSet<string>(list, StringComparer.Ordinal);
    }

    private static List<string> ParseStringList(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<List<string>>(json, StorageJsonOptions) ?? [];

    private static List<AgentMcpDiscoveredToolDto> ParseDiscoveredTools(string? json) =>
        string.IsNullOrWhiteSpace(json)
            ? []
            : JsonSerializer.Deserialize<List<AgentMcpDiscoveredToolDto>>(json, StorageJsonOptions) ?? [];

    private static string? TryExtractHost(string? endpoint) =>
        !string.IsNullOrWhiteSpace(endpoint) && Uri.TryCreate(endpoint, UriKind.Absolute, out var uri)
            ? uri.Host
            : null;

    private static string MapErrorMessage(string code) => code switch
    {
        "AGENT_MCP_HTTPS_REQUIRED" => "非本机环回 MCP 网关必须使用 HTTPS 协议",
        "AGENT_MCP_ENDPOINT_BLOCKED" => "该 MCP 地址命中内网/云元数据安全防护策略，禁止访问",
        "AGENT_MCP_ENDPOINT_UNREACHABLE" => "无法解析 MCP 服务域名",
        _ => "MCP 网关地址格式无效"
    };

    private static AgentMcpServerDto MapDto(AgentMcpServerRecord x) => new(
        Id: x.Id,
        Name: x.Name,
        Slug: x.Slug,
        Description: x.Description,
        TransportType: x.TransportType,
        Endpoint: x.Endpoint,
        EndpointHost: TryExtractHost(x.Endpoint),
        AuthType: x.AuthType,
        AuthHeaderName: x.AuthHeaderName,
        HasAuthSecret: !string.IsNullOrEmpty(x.EncryptedAuthSecret),
        AuthSecretMask: x.AuthSecretMask,
        AllowedTools: ParseStringList(x.AllowedToolsJson),
        ReadOnlyTools: ParseStringList(x.ReadOnlyToolsJson),
        RequireApprovalForAllTools: x.RequireApprovalForAllTools,
        RequiredPermission: x.RequiredPermission,
        TimeoutSeconds: x.TimeoutSeconds,
        IsEnabled: x.IsEnabled,
        SortOrder: x.SortOrder,
        DiscoveredTools: ParseDiscoveredTools(x.LastDiscoveredToolsJson),
        LastSyncedAtUtc: x.LastSyncedAtUtc,
        CreatedAtUtc: x.CreatedAtUtc,
        UpdatedAtUtc: x.UpdatedAtUtc,
        RowVersion: x.RowVersion.ToString("D"));

    [LoggerMessage(Level = LogLevel.Warning, Message = "MCP connectivity test failed for server {ServerId} ({Slug}, TraceId: {TraceId})")]
    private static partial void LogMcpTestFailed(ILogger logger, Exception ex, Guid serverId, string slug, string traceId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to load runtime MCP tools for server {ServerId} ({Slug})")]
    private static partial void LogMcpRuntimeLoadFailed(ILogger logger, Exception ex, Guid serverId, string slug);
}
