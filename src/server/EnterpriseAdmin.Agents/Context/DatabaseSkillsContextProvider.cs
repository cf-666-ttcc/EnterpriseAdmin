namespace EnterpriseAdmin.Agents.Context;

/// <summary>
/// Database-managed operational Runbook / SOP item projected into official
/// <see cref="Microsoft.Agents.AI.AgentSkillsProvider"/> via <see cref="Microsoft.Agents.AI.AgentInlineSkill"/>.
/// </summary>
public sealed record AgentRunbookItem(
    string Slug,
    string Name,
    string Category,
    string Description,
    string ContentMarkdown);
