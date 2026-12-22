using System.ComponentModel;
using System.Globalization;
using System.Text;
using EnterpriseAdmin.Agents.Contracts;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Agents.Tools;

/// <summary>
/// Dynamic Function Tools catalog aligned with Microsoft Agent Framework Step 20 (DynamicFunctionTools).
/// When an agent's authorized tool set exceeds <see cref="DefaultActivationThreshold"/>, only core read-only
/// tools plus a lightweight <c>request_tools</c> discovery tool are sent to the LLM initially. When the model
/// calls <c>request_tools</c>, matching pre-authorized tools (already RBAC-checked and wrapped with
/// <see cref="ApprovalRequiredAIFunction"/> where required) are injected into the active
/// <see cref="FunctionInvokingChatClient.CurrentContext"/> <c>Options.Tools</c> list for subsequent iterations.
/// </summary>
public sealed class DynamicToolCatalogPlugin
{
    public const int DefaultActivationThreshold = 16;
    public const int DefaultCoreToolLimit = 6;
    public const string RequestToolsFunctionName = "request_tools";

    private readonly List<AgentToolDescriptor> _deferredTools;
    private readonly IReadOnlyDictionary<string, List<AgentToolDescriptor>> _catalogByCategory;
    private readonly Func<AITool, AITool>? _toolWrapper;

    public DynamicToolCatalogPlugin(
        IReadOnlyList<AgentToolDescriptor> allAuthorizedTools,
        int coreToolLimit = DefaultCoreToolLimit,
        Func<AITool, AITool>? toolWrapper = null)
    {
        ArgumentNullException.ThrowIfNull(allAuthorizedTools);
        _toolWrapper = toolWrapper;

        var coreCount = Math.Clamp(coreToolLimit, 0, allAuthorizedTools.Count);
        var coreDescriptors = allAuthorizedTools
            .Where(d => !d.Metadata.RequiresApproval
                        && d.Tool is not ApprovalRequiredAIFunction
                        && !d.Metadata.Category.StartsWith("mcp:", StringComparison.OrdinalIgnoreCase))
            .Take(coreCount)
            .ToList();

        var coreNames = coreDescriptors
            .Select(d => d.Metadata.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        _deferredTools = allAuthorizedTools
            .Where(d => !coreNames.Contains(d.Metadata.Name))
            .ToList();

        _catalogByCategory = _deferredTools
            .GroupBy(d => string.IsNullOrWhiteSpace(d.Metadata.Category) ? "general" : d.Metadata.Category.Trim(), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        var requestToolsFn = CreateRequestToolsFunction();
        var initial = new List<AITool>(coreDescriptors.Count + 1);
        foreach (var desc in coreDescriptors)
        {
            initial.Add(Wrap(desc.Tool));
        }
        initial.Add(requestToolsFn);

        InitialTools = initial;
        ContextProvider = new DynamicToolCatalogContextProvider(_catalogByCategory);
    }

    public IReadOnlyList<AITool> InitialTools { get; }

    public AIContextProvider ContextProvider { get; }

    public int DeferredToolCount => _deferredTools.Count;

    public static bool ShouldActivate(int authorizedToolCount, int activationThreshold = DefaultActivationThreshold) =>
        authorizedToolCount > activationThreshold;

    private AITool Wrap(AITool tool) => _toolWrapper is not null ? _toolWrapper(tool) : tool;

    private AIFunction CreateRequestToolsFunction()
    {
        return AIFunctionFactory.Create(
            [Description("Dynamically load additional authorized tools on demand by category or keyword when your current tool set lacks a needed capability.")]
            (
                [Description("Category name(s) or keywords describing the capability needed (e.g. 'monitoring', 'audit', 'mcp:jira', or 'user role').")]
                string query
            ) => LoadMatchingToolsIntoAmbientContext(query),
            name: RequestToolsFunctionName);
    }

    internal string LoadMatchingToolsIntoAmbientContext(string query)
    {
        var context = FunctionInvokingChatClient.CurrentContext;
        var activeTools = context?.Options?.Tools;
        if (activeTools is null)
        {
            return "Unable to load additional tools because ChatOptions.Tools is unavailable in the current invocation context.";
        }

        return LoadMatchingToolsInto(activeTools, query);
    }

    internal string LoadMatchingToolsInto(IList<AITool> targetTools, string query)
    {
        var normalizedQuery = query?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedQuery))
        {
            return $"Please specify a category or keyword. Available deferred categories: {string.Join(", ", _catalogByCategory.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))}.";
        }

        var tokens = normalizedQuery
            .Split([' ', ',', ';', '|', '\t', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(t => t.Length > 0)
            .ToArray();

        var loadAll = tokens.Any(t => string.Equals(t, "all", StringComparison.OrdinalIgnoreCase) || t == "*");
        var existingNames = targetTools
            .Select(GetToolName)
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var added = new List<string>();
        var alreadyLoaded = new List<string>();

        foreach (var desc in _deferredTools)
        {
            var matched = loadAll || tokens.Any(token =>
                desc.Metadata.Category.Contains(token, StringComparison.OrdinalIgnoreCase)
                || desc.Metadata.Name.Contains(token, StringComparison.OrdinalIgnoreCase)
                || desc.Metadata.Description.Contains(token, StringComparison.OrdinalIgnoreCase));

            if (!matched)
            {
                continue;
            }

            if (existingNames.Add(desc.Metadata.Name))
            {
                targetTools.Add(Wrap(desc.Tool));
                added.Add(desc.Metadata.Name);
            }
            else
            {
                alreadyLoaded.Add(desc.Metadata.Name);
            }
        }

        if (added.Count > 0)
        {
            return $"Loaded {added.Count} tool(s): {string.Join(", ", added)}. You can invoke them directly now.";
        }

        if (alreadyLoaded.Count > 0)
        {
            return $"Matching tool(s) are already loaded: {string.Join(", ", alreadyLoaded)}.";
        }

        return $"No authorized deferred tools matched '{normalizedQuery}'. Available categories: {string.Join(", ", _catalogByCategory.Keys.OrderBy(k => k, StringComparer.OrdinalIgnoreCase))}.";
    }

    private static string? GetToolName(AITool tool) => tool.Name;

    private sealed class DynamicToolCatalogContextProvider(
        IReadOnlyDictionary<string, List<AgentToolDescriptor>> catalogByCategory) : AIContextProvider
    {
        protected override ValueTask<AIContext> ProvideAIContextAsync(InvokingContext context, CancellationToken cancellationToken = default)
        {
            if (catalogByCategory.Count == 0)
            {
                return ValueTask.FromResult(new AIContext());
            }

            var sb = new StringBuilder();
            sb.AppendLine("## On-Demand Tool Catalog");
            sb.AppendLine($"Additional authorized tools are available on demand to keep context compact. Call `{RequestToolsFunctionName}(query)` with a category or keyword before invoking any deferred tool:");
            foreach (var (category, items) in catalogByCategory.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase))
            {
                var sampleNames = string.Join(", ", items.Take(5).Select(i => i.Metadata.Name));
                var more = items.Count > 5 ? $" (+{items.Count - 5} more)" : string.Empty;
                sb.AppendLine(CultureInfo.InvariantCulture, $"- **{category}** ({items.Count}): {sampleNames}{more}");
            }

            return ValueTask.FromResult(new AIContext { Instructions = sb.ToString().TrimEnd() });
        }
    }
}
