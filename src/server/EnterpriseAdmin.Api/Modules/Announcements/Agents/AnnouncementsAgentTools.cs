using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Factory;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Announcements.Dtos;
using EnterpriseAdmin.Api.Modules.Announcements.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Announcements.Agents;

public sealed class AnnouncementsAgentTools(
    IAuthorizationScopeService authScope,
    AnnouncementService? announcementService = null)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> CreateAnnouncementDraftAsync(
        IAgentUserContext user,
        string title,
        string body,
        string? summary,
        CancellationToken ct)
    {
        var liveUser = await authScope.GetCurrentUserContextAsync(user.UserId, ct);
        if (!liveUser.PermissionCodes.Contains(AnnouncementsModule.Manage, StringComparer.Ordinal))
        {
            return $"Access denied: missing required permission '{AnnouncementsModule.Manage}'.";
        }

        if (announcementService is null)
        {
            return "Tool unavailable: announcement service is not registered.";
        }

        if (string.IsNullOrWhiteSpace(title) || string.IsNullOrWhiteSpace(body))
        {
            return "Invalid argument: title and body are required.";
        }

        try
        {
            var draft = new Draft(
                Title: title.Trim(),
                Body: body.Trim(),
                Audience: new Audience(All: true, Departments: [], Roles: [], Users: []),
                RequireAcknowledgement: false,
                Files: [],
                Version: null,
                Summary: string.IsNullOrWhiteSpace(summary) ? null : summary.Trim());

            var created = await announcementService.SaveAsync(
                new SaveAnnouncementCommand(user.UserId, null, draft, user.TraceId), ct);
            return JsonSerializer.Serialize(new
            {
                created.Id,
                created.Title,
                created.Status,
                note = "Draft created only. Publishing requires manual review on the Announcements page."
            }, CompactJson);
        }
        catch (ApiException ex)
        {
            return $"Tool error ({ex.Code}): {ex.Title}";
        }
    }
}

public sealed class AnnouncementsAgentToolProvider(AnnouncementsAgentTools tools) : IAgentToolCatalogProvider
{
    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("create_announcement_draft", "announcements", AnnouncementsModule.Manage, true, "基于排查结论创建公告草稿（仅保存草稿、严禁自动发布，受 HITL 人工审批保护）。")
    ];

    private static readonly IReadOnlyList<AgentToolCatalogItem> CatalogItems = DeclaredSpecs
        .Select(s => new AgentToolCatalogItem(s.Name, s.Description ?? s.Name, s.RequiredPermission, s.IsWriteOperation, s.Category, AnnouncementsModule.ModuleKey))
        .ToList();

    public string OwnerModuleKey => AnnouncementsModule.ModuleKey;

    public IReadOnlyList<AgentToolCatalogItem> DescribeTools() => CatalogItems;

    public IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools)
    {
        if (!userContext.HasPermission(AnnouncementsModule.Manage))
        {
            return [];
        }

        if (allowedToolNames is not null && !allowedToolNames.Contains("create_announcement_draft"))
        {
            return [];
        }

        var draftFn = AIFunctionFactory.Create(
            (
                [Description("Announcement draft title (max 180 chars).")] string title,
                [Description("Announcement draft body content.")] string body,
                [Description("Optional short summary (max 500 chars).")] string? summary = null,
                CancellationToken ct = default) =>
                tools.CreateAnnouncementDraftAsync(userContext, title, body, summary, ct),
            name: "create_announcement_draft",
            description: "Creates an unpublished incident announcement draft ONLY (never auto-publishes). Requires announcements.manage permission.");

        return
        [
            new AgentToolDescriptor(
                EnterpriseAgentFactory.WrapWriteTool(draftFn, requireApprovalForWriteTools),
                new AgentToolMetadata("create_announcement_draft", DeclaredSpecs[0].Description!, AnnouncementsModule.Manage, requireApprovalForWriteTools, "announcements"))
        ];
    }
}
