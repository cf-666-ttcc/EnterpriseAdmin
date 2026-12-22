namespace EnterpriseAdmin.Api.Modules.Logging.Contracts;

public static class AuthLogEventTypes
{
    public const string LoginSuccess = "LoginSuccess";
    public const string LoginFailure = "LoginFailure";
    public const string AccountLocked = "AccountLocked";
    public const string Logout = "Logout";
    public const string SessionRevoked = "SessionRevoked";
    public const string IpBlocked = "IpBlocked";
}

public static class OperationOutcomes
{
    public const string Success = "Success";
    public const string Failure = "Failure";
    public const string Denied = "Denied";
}

public static class ExceptionSources
{
    public const string Http = "Http";
    public const string Hangfire = "Hangfire";
    public const string Cap = "Cap";
    public const string OutboundHttp = "OutboundHttp";
    public const string System = "System";
}

public static class DataChangeOperations
{
    public const string Insert = "Insert";
    public const string Update = "Update";
    public const string Delete = "Delete";
    public const string SoftDelete = "SoftDelete";
    public const string Restore = "Restore";
}

public static class PermissionChangeCategories
{
    public const string RoleDefinition = "RoleDefinition";
    public const string RoleGrant = "RoleGrant";
    public const string RoleMenu = "RoleMenu";
    public const string UserRole = "UserRole";
    public const string MenuDefinition = "MenuDefinition";
}

public static class PolicyHitTypes
{
    public const string Permission = "Permission";
    public const string DataScope = "DataScope";
    public const string IpAllowlist = "IpAllowlist";
    public const string MaintenanceMode = "MaintenanceMode";
    public const string Csrf = "Csrf";
    public const string MustChangePassword = "MustChangePassword";
    public const string ModuleState = "ModuleState";
}

public static class PolicyDecisions
{
    public const string Allow = "Allow";
    public const string Deny = "Deny";
}

public static class SystemEventCategories
{
    public const string BackgroundJob = "BackgroundJob";
    public const string RecurringTask = "RecurringTask";
    public const string IntegrationEvent = "IntegrationEvent";
    public const string RealtimePush = "RealtimePush";
}

public static class SystemEventDirections
{
    public const string Executed = "Executed";
    public const string Published = "Published";
    public const string Consumed = "Consumed";
    public const string Sent = "Sent";
}

public static class SystemEventStatuses
{
    public const string Succeeded = "Succeeded";
    public const string Failed = "Failed";
}
