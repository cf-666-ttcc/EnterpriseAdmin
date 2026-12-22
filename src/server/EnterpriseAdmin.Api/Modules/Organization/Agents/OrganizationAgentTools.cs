using System.ComponentModel;
using System.Text.Encodings.Web;
using System.Text.Json;
using EnterpriseAdmin.Agents.Contracts;
using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;

namespace EnterpriseAdmin.Api.Modules.Organization.Agents;

public sealed class OrganizationAgentTools(
    AppDbContext db,
    IAuthorizationScopeService authScope)
{
    private static readonly JsonSerializerOptions CompactJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public async Task<string> ListUsersComplianceSummaryAsync(
        IAgentUserContext user,
        bool? onlyInactive,
        int limit,
        CancellationToken ct)
    {
        var liveUser = await authScope.GetCurrentUserContextAsync(user.UserId, ct);
        if (!liveUser.PermissionCodes.Contains(OrganizationModule.UsersRead, StringComparer.Ordinal))
        {
            return $"Access denied: missing permission '{OrganizationModule.UsersRead}'.";
        }

        var (_, scope) = await authScope.RequirePermissionWithContextAsync(
            new PermissionScopeQuery(user.UserId, OrganizationModule.UsersRead), ct);
        var query = authScope.ApplyUserScope(
            db.Users.AsNoTracking(), user.UserId, scope, u => u.Id, u => u.DepartmentId);
        if (onlyInactive == true)
        {
            query = query.Where(u => !u.IsActive);
        }

        var clamped = Math.Clamp(limit <= 0 ? 20 : limit, 1, 50);
        var users = await query
            .OrderByDescending(u => u.UpdatedAtUtc)
            .Take(clamped)
            .Select(u => new
            {
                u.Id,
                u.UserName,
                u.DisplayName,
                u.IsActive,
                u.DepartmentId,
                u.LockoutEnabled,
                u.LockoutEnd,
                u.UpdatedAtUtc
            })
            .ToListAsync(ct);

        return JsonSerializer.Serialize(new
        {
            ReturnedCount = users.Count,
            Users = users
        }, CompactJson);
    }
}

public sealed class OrganizationAgentToolProvider(OrganizationAgentTools tools) : IAgentToolCatalogProvider
{
    public const string ModuleKey = "organization";

    internal static readonly IReadOnlyList<ModuleAgentToolSpec> DeclaredSpecs =
    [
        new("list_users_compliance_summary", "identity", OrganizationModule.UsersRead, false, "按实时数据范围汇总账号启停、锁定状态与更新时间，排查停用/异常账号。")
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
        if (!userContext.HasPermission(OrganizationModule.UsersRead))
        {
            return [];
        }

        if (allowedToolNames is not null && !allowedToolNames.Contains("list_users_compliance_summary"))
        {
            return [];
        }

        return
        [
            new AgentToolDescriptor(
                AIFunctionFactory.Create(
                    (
                        [Description("Set true to return only disabled/inactive accounts.")] bool? onlyInactive = null,
                        [Description("Max accounts to return (1-50, default 20).")] int limit = 20,
                        CancellationToken ct = default) =>
                        tools.ListUsersComplianceSummaryAsync(userContext, onlyInactive, limit <= 0 ? 20 : limit, ct),
                    name: "list_users_compliance_summary",
                    description: "Lists scoped user accounts with active and lockout status for compliance audits."),
                new AgentToolMetadata("list_users_compliance_summary", DeclaredSpecs[0].Description!, OrganizationModule.UsersRead, false, "identity"))
        ];
    }
}
