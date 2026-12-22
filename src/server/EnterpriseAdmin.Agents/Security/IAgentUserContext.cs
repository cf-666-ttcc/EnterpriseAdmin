namespace EnterpriseAdmin.Agents.Security;

/// <summary>
/// Represents the authenticated caller context used for tool-level authorization,
/// prompt context grounding, and per-user session isolation.
/// Migrated and extended from EnterpriseAgentPlatform.Core.Security.IUserContext.
/// </summary>
public interface IAgentUserContext
{
    Guid UserId { get; }

    string UserName { get; }

    string DisplayName { get; }

    string TenantId { get; }

    Guid? DepartmentId { get; }

    string TraceId { get; }

    IReadOnlySet<string> Permissions { get; }

    bool HasPermission(string permissionCode);

    bool HasScope(string scope) => HasPermission(scope);
}
