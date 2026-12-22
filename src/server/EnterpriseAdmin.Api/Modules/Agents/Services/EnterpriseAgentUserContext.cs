using EnterpriseAdmin.Agents.Security;
using EnterpriseAdmin.Api.Common.Authorization;

namespace EnterpriseAdmin.Api.Modules.Agents.Services;

/// <summary>
/// Adapts EnterpriseAdmin's real-time UserAuthContext into EnterpriseAdmin.Agents.Security.IAgentUserContext.
/// </summary>
public sealed class EnterpriseAgentUserContext : IAgentUserContext
{
    private readonly HashSet<string> _permissions;

    public EnterpriseAgentUserContext(UserAuthContext authContext, string traceId, string tenantId = "default")
    {
        ArgumentNullException.ThrowIfNull(authContext);

        UserId = authContext.UserId;
        UserName = authContext.UserName;
        DisplayName = authContext.DisplayName;
        DepartmentId = authContext.DepartmentId;
        TenantId = tenantId;
        TraceId = traceId;
        _permissions = new HashSet<string>(authContext.PermissionCodes, StringComparer.Ordinal);
    }

    public Guid UserId { get; }
    public string UserName { get; }
    public string DisplayName { get; }
    public string TenantId { get; }
    public Guid? DepartmentId { get; }
    public string TraceId { get; }
    public IReadOnlySet<string> Permissions => _permissions;

    public bool HasPermission(string permissionCode) =>
        !string.IsNullOrWhiteSpace(permissionCode) && _permissions.Contains(permissionCode);
}
