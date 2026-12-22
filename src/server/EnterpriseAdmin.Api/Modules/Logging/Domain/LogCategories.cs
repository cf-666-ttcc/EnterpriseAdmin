namespace EnterpriseAdmin.Api.Modules.Logging.Domain;

public static class LogCategoryKeys
{
    public const string Access = "access";
    public const string Operations = "operations";
    public const string Auth = "auth";
    public const string Exceptions = "exceptions";
    public const string DataChanges = "data_changes";
    public const string FieldChanges = "field_changes";
    public const string PermissionChanges = "permission_changes";
    public const string PolicyHits = "policy_hits";
    public const string OutboundHttp = "outbound_http";
    public const string SystemEvents = "system_events";
}

public static class LogTableNames
{
    public const string Access = "log_access";
    public const string Operations = "log_operations";
    public const string Auth = "log_auth";
    public const string Exceptions = "log_exceptions";
    public const string DataChanges = "log_data_changes";
    public const string FieldChanges = "log_field_changes";
    public const string PermissionChanges = "log_permission_changes";
    public const string PolicyHits = "log_policy_hits";
    public const string OutboundHttp = "log_outbound_http";
    public const string SystemEvents = "log_system_events";

    public static readonly IReadOnlyList<string> All =
    [
        Access,
        Operations,
        Auth,
        Exceptions,
        DataChanges,
        FieldChanges,
        PermissionChanges,
        PolicyHits,
        OutboundHttp,
        SystemEvents
    ];
}

public static class DeviceTypes
{
    public const string Desktop = "Desktop";
    public const string Mobile = "Mobile";
    public const string Tablet = "Tablet";
    public const string Bot = "Bot";
    public const string ApiClient = "ApiClient";
    public const string Unknown = "Unknown";
}
