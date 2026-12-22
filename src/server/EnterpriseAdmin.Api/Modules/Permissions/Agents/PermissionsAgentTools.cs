using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Permissions.Agents;

public sealed class PermissionsAgentTools(
    AppDbContext db,
    IAuthorizationScopeService authScope)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> ListRolesSummaryAsync(IAgentUserContext user, CancellationToken ct)
    {
        var liveUser = await authScope.GetCurrentUserContextAsync(user.UserId, ct);
        if (!liveUser.PermissionCodes.Contains(PermissionsModule.RolesRead, StringComparer.Ordinal))
        {
            return $"Access denied: missing permission '{PermissionsModule.RolesRead}'.";
        }

        var roles = await db.Roles.AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new
            {
                r.Id,
                r.Name,
                r.Description,
                r.IsSystemProtected,
                PermissionCount = r.PermissionGrants.Count,
                MemberCount = db.UserRoles.Count(ur => ur.RoleId == r.Id)
            })
            .Take(50)
            .ToListAsync(ct);

        return JsonSerializer.Serialize(new { Total = roles.Count, Roles = roles }, CompactJson);
    }
}

public sealed class PermissionsAgentToolProvider(PermissionsAgentTools tools) : IAgentToolCatalogProvider
{
    public const string ModuleKey = "permissions";

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("list_roles_summary", "rbac", PermissionsModule.RolesRead, false, "汇总角色清单、权限项数量与成员数，用于识别高权限角色与过度授权风险。")
    ];

    private static readonly IReadOnlyList<AgentToolCatalogItem> CatalogItems = DeclaredSpecs
        .Select(s => new AgentToolCatalogItem(s.Name, s.Description ?? s.Name, s.RequiredPermission, s.IsWriteOperation, s.Category, ModuleKey))
        .ToList();

    public string OwnerModuleKey => ModuleKey;

    public IReadOnlyList<AgentToolCatalogItem> DescribeTools() => CatalogItems;

    public IReadOnlyList<AgentToolDescriptor> CreateTools(
        IAgentUserContext userContext,
        IReadOnlySet<string>? allowedToolNames,
        bool requireApprovalForWriteTools)
    {
        if (!userContext.HasPermission(PermissionsModule.RolesRead))
        {
            return [];
        }

        if (allowedToolNames is not null && !allowedToolNames.Contains("list_roles_summary"))
        {
            return [];
        }

        return
        [
            new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (CancellationToken ct) => tools.ListRolesSummaryAsync(userContext, ct),
                    name: "list_roles_summary",
                    description: "Lists roles with permission counts and member counts for RBAC compliance review."),
                new AgentToolMetadata("list_roles_summary", DeclaredSpecs[0].Description!, PermissionsModule.RolesRead, false, "rbac"))
        ];
    }
}
