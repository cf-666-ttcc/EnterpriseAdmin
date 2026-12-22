using System.ComponentModel;
using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Microsoft.Agents.AI;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Agents.Context;

public sealed record AgentLongTermMemoryItem(
    Guid Id,
    string Scope,
    string Category,
    string Content,
    string Keywords,
    string? ModuleKey,
    int Importance,
    bool IsPinned,
    DateTime UpdatedAtUtc);

public interface IAgentMemoryStoreBridge
{
    Task<IReadOnlyList<AgentLongTermMemoryItem>> RecallAsync(string? currentInput, int limit, CancellationToken ct);

    Task<AgentLongTermMemoryItem> SaveAsync(
        string content,
        string category,
        string? keywords,
        int importance,
        string scope,
        CancellationToken ct);

    Task<IReadOnlyList<AgentLongTermMemoryItem>> SearchAsync(
        string query,
        string? category,
        CancellationToken ct);

    Task<bool> ForgetAsync(Guid memoryId, CancellationToken ct);
}

/// <summary>
/// Cross-session long-term memory AIContextProvider (Personal user memories + RBAC-filtered team/module shared memories).
/// Injects relevant &lt;long_term_memories&gt; prior to each AI invocation and exposes save_memory / search_memories / forget_memory tools.
/// </summary>
public sealed class EnterpriseMemoryContextProvider(
    IAgentMemoryStoreBridge store,
    bool exposeMemoryTools = true) : AIContextProvider
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    protected override async ValueTask<AIContext> ProvideAIContextAsync(
        InvokingContext context,
        CancellationToken cancellationToken = default)
    {
        var latestUserText = context.AIContext.Messages?
            .LastOrDefault(m => m.Role == ChatRole.User && !string.IsNullOrWhiteSpace(m.Text))
            ?.Text;

        var recalled = await store.RecallAsync(latestUserText, limit: 12, cancellationToken).ConfigureAwait(false);

        var sb = new StringBuilder();
        sb.AppendLine("## Cross-Session Long-Term Memory");
        if (recalled.Count > 0)
        {
            sb.AppendLine("<long_term_memories>");
            foreach (var m in recalled)
            {
                var scopeTag = string.Equals(m.Scope, "Shared", StringComparison.OrdinalIgnoreCase) ? "Shared" : "Personal";
                var pinTag = m.IsPinned ? ", pinned=true" : string.Empty;
                var modTag = string.IsNullOrWhiteSpace(m.ModuleKey) ? string.Empty : $", module={m.ModuleKey}";
                sb.AppendLine(
                    CultureInfo.InvariantCulture,
                    $"- [id={m.Id:D}, scope={scopeTag}, category={m.Category}, importance={m.Importance}{pinTag}{modTag}] {m.Content}");
            }

            sb.AppendLine("</long_term_memories>");
        }
        else
        {
            sb.AppendLine("No stored cross-session memories matched yet.");
        }

        if (exposeMemoryTools)
        {
            sb.AppendLine("When the user states durable personal preferences, module ownership, recurring troubleshooting facts, or explicitly asks you to remember/forget something across sessions, use `save_memory`, `search_memories`, or `forget_memory`. Never store secrets, passwords, or ephemeral tokens in memory.");
        }

        AITool[] tools = exposeMemoryTools
            ?
            [
                AIFunctionFactory.Create(
                    async (
                        [Description("Concise, self-contained fact, preference, operational procedure, or constraint to remember across sessions (no secrets).")] string content,
                        [Description("Memory category: Preference, Fact, Procedure, or Constraint.")] string category = "Fact",
                        [Description("Comma-separated search keywords.")] string? keywords = null,
                        [Description("Importance from 1 (low) to 5 (critical).")] int importance = 3,
                        [Description("Memory scope: 'User' for personal memory (default), or 'Shared' for team/module memory if caller has agents.manage.")] string scope = "User",
                        CancellationToken ct = default) =>
                    {
                        var saved = await store.SaveAsync(content, category, keywords, importance, scope, ct).ConfigureAwait(false);
                        return JsonSerializer.Serialize(new
                        {
                            saved = true,
                            saved.Id,
                            saved.Scope,
                            saved.Category,
                            saved.Importance,
                            saved.Content
                        }, CompactJson);
                    },
                    name: "save_memory",
                    description: "Persists a durable user preference, operational fact, troubleshooting procedure, or constraint into cross-session long-term memory."),

                AIFunctionFactory.Create(
                    async (
                        [Description("Keyword or topic to search in personal and permitted shared memories.")] string query,
                        [Description("Optional category filter: Preference, Fact, Procedure, or Constraint.")] string? category = null,
                        CancellationToken ct = default) =>
                    {
                        var items = await store.SearchAsync(query, category, ct).ConfigureAwait(false);
                        return JsonSerializer.Serialize(items, CompactJson);
                    },
                    name: "search_memories",
                    description: "Searches cross-session personal and permitted team/module shared memories by keyword or category."),

                AIFunctionFactory.Create(
                    async (
                        [Description("Exact GUID of the memory entry to remove.")] string memoryId,
                        CancellationToken ct = default) =>
                    {
                        if (!Guid.TryParse(memoryId, out var id))
                        {
                            return "Invalid memoryId GUID format.";
                        }

                        var deleted = await store.ForgetAsync(id, ct).ConfigureAwait(false);
                        return deleted
                            ? $"Memory {id:D} has been forgotten."
                            : $"Memory {id:D} was not found or cannot be deleted by current user.";
                    },
                    name: "forget_memory",
                    description: "Deletes a cross-session memory entry by its ID when requested by the user or when superseded.")
            ]
            : [];

        return new AIContext
        {
            Instructions = sb.ToString(),
            Tools = tools
        };
    }
}
