using EnterpriseAdmin.Agents.Security;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;

namespace EnterpriseAdmin.Agents.Contracts;

public sealed record AgentToolCatalogItem(
    string Name,
    string Description,
    string? RequiredPermission,
    bool IsWriteOperation,
    string Category,
    string OwnerModuleKey);

public sealed record AgentToolMetadata(
    string Name,
    string Description,
    string? RequiredPermission,
    bool RequiresApproval,
    string Category);

public sealed record AgentToolDescriptor(
    AITool Tool,
    AgentToolMetadata Metadata);

public sealed record AgentToolInvocationRecord(
    string AgentName,
    string ToolName,
    bool Succeeded,
    long DurationMs,
    string? FailureCode);

/// <summary>
/// Extension contract allowing EnterpriseAdmin modules (Core ops modules or Full example modules)
/// to contribute permission-aware tools to a named agent without tight coupling.
/// </summary>
public interface IAgentToolProvider
{
    string AgentName { get; }

    IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        bool requireApprovalForWriteTools);
}

/// <summary>
/// Global named tool catalog contract allowing any module to expose permission-aware tools
/// to the database-driven Agent Maintenance Platform without hardcoding agent names.
/// </summary>
public interface IAgentToolCatalogProvider
{
    string OwnerModuleKey { get; }

    IReadOnlyList<AgentToolCatalogItem> DescribeTools();

    IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools);
}

public sealed record AgentDefinition(
    string Name,
    string DisplayName,
    string Description,
    string SystemInstructions,
    string? SkillSubdirectory,
    IReadOnlyList<string> SuggestedPrompts,
    string Icon = "RobotOutlined",
    string Category = "operations",
    string? RequiredPermission = null,
    IReadOnlyList<string>? DefaultAllowedTools = null);

/// <summary>
/// Lightweight untrusted page metadata sent by the frontend global Copilot.
/// Backend enrichers must treat this strictly as lookup coordinates and re-authorize live data access.
/// </summary>
public sealed record AgentPageContext(
    string? ModuleKey,
    string? RoutePath,
    string? EntityType,
    string? EntityId,
    string? TitleHint = null);

/// <summary>
/// Authorized, sanitized business summary produced by a module's IAgentContextEnricher.
/// </summary>
public sealed record AgentContextSnippet(
    string ModuleKey,
    string EntityType,
    string Title,
    string SummaryMarkdown);

/// <summary>
/// Extension contract allowing any module to resolve live, permission-checked entity context
/// for the global Copilot without coupling Agents to business modules.
/// </summary>
public interface IAgentContextEnricher
{
    string ModuleKey { get; }

    bool CanHandle(string? entityType);

    Task<AgentContextSnippet?> EnrichAsync(
        AgentPageContext pageContext,
        IAgentUserContext userContext,
        CancellationToken ct);
}

public sealed record AgentBackgroundRunRequest(
    string OwnerModuleKey,
    string Purpose,
    string Instructions,
    string Prompt,
    string? PreferredAgentSlug = null,
    Guid? ActingUserId = null,
    IReadOnlyCollection<string>? AllowedToolNames = null,
    int MaxToolRounds = 4,
    string? TraceId = null);

public sealed record AgentBackgroundRunResult(
    bool Succeeded,
    string? OutputText,
    string? ProviderName,
    string? Model,
    long? InputTokens,
    long? OutputTokens,
    string? FailureCode,
    string? FailureMessage);

/// <summary>
/// Generic background read-only AI execution contract allowing any module event handler or job
/// to invoke AI analysis with unified module-policy checks, daily token budgets, redaction, and auditing.
/// </summary>
public interface IAgentBackgroundRunner
{
    Task<AgentBackgroundRunResult> RunReadOnlyAsync(
        AgentBackgroundRunRequest request,
        CancellationToken ct);
}

/// <summary>
/// Declarative capability switches controlling which host runtime features attach to an agent.
/// Keeps AgentRuntimeService free of hardcoded agent-name branches when new modules onboard.
/// </summary>
public sealed record AgentCapabilities(
    bool AllowMcpTools = false,
    bool AllowHistoricalKnowledgeRag = false,
    bool AllowDatabaseSkills = true,
    bool AllowTodoTracking = true,
    bool AllowContextCompaction = true);

/// <summary>
/// DI registration entry binding a declarative AgentDefinition to its optional owner module and capabilities.
/// </summary>
public sealed record AgentRegistration(
    AgentDefinition Definition,
    AgentCapabilities Capabilities,
    string? OwnerModuleKey = null);

public sealed record AgentOpsLogSummaryItem(
    string Action,
    string? ResourceType,
    string? ResourceId,
    string Outcome,
    string? TraceId,
    DateTime CreatedAtUtc);

/// <summary>
/// Narrow read-only query contract implemented by the Logging module so Agents background workflows
/// (alert diagnosis and ops digests) can inspect recent operation logs without referencing Modules.Logging.
/// </summary>
public interface IAgentOpsLogReader
{
    Task<IReadOnlyList<AgentOpsLogSummaryItem>> QueryRecentOperationLogsAsync(
        DateTime sinceUtc,
        string? traceId,
        string? actionSubstring,
        bool onlyAbnormal,
        int limit,
        CancellationToken ct);
}

public static class AgentServiceCollectionExtensions
{
    /// <summary>
    /// Registers an agent declaratively so any module can plug into the shared AI Center runtime
    /// without modifying AgentsModule or AgentRuntimeService.
    /// </summary>
    public static IServiceCollection AddEnterpriseAgent(
        this IServiceCollection services,
        AgentDefinition definition,
        AgentCapabilities? capabilities = null,
        string? ownerModuleKey = null)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentException.ThrowIfNullOrWhiteSpace(definition.Name);

        services.AddSingleton(new AgentRegistration(
            definition,
            capabilities ?? new AgentCapabilities(),
            ownerModuleKey));
        return services;
    }

    public static IServiceCollection AddAgentToolProvider<TProvider>(
        this IServiceCollection services)
        where TProvider : class, IAgentToolProvider
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IAgentToolProvider, TProvider>();
        return services;
    }

    public static IServiceCollection AddAgentToolCatalogProvider<TProvider>(
        this IServiceCollection services)
        where TProvider : class, IAgentToolCatalogProvider
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IAgentToolCatalogProvider, TProvider>();
        return services;
    }

    public static IServiceCollection AddAgentContextEnricher<TEnricher>(
        this IServiceCollection services)
        where TEnricher : class, IAgentContextEnricher
    {
        ArgumentNullException.ThrowIfNull(services);
        services.AddScoped<IAgentContextEnricher, TEnricher>();
        return services;
    }
}
