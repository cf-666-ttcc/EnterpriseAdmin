namespace EnterpriseAdmin.Api.Common.Configuration;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public bool RequireHttpsMetadata { get; set; }
    public string? CookieSecurePolicy { get; set; }
    public int IdleTimeoutMinutes { get; set; } = 480;
    public int AbsoluteTimeoutHours { get; set; } = 12;
    public int MaxFailedAccessAttempts { get; set; } = 5;
    public int LockoutMinutes { get; set; } = 15;
}

public sealed class LimitsOptions
{
    public const string SectionName = "Limits";

    public long MaxRequestBodyBytes { get; set; } = 1 * 1024 * 1024;
    public long MaxUploadFileBytes { get; set; } = 10 * 1024 * 1024;
}

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    public int LoginPermitLimit { get; set; } = 10;
    public int LoginWindowSeconds { get; set; } = 60;
    public int ExportPermitLimit { get; set; } = 10;
    public int ExportWindowSeconds { get; set; } = 60;
    public int ImportPermitLimit { get; set; } = 10;
    public int ImportWindowSeconds { get; set; } = 60;
    public int ApiPermitLimit { get; set; } = 120;
    public int ApiWindowSeconds { get; set; } = 60;
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    public string Provider { get; set; } = "LocalPrivate";
    public string? LocalPath { get; set; }
    public string? LocalRootPath { get; set; }

    public string ResolveRootPath(string contentRootPath)
    {
        var configured = !string.IsNullOrWhiteSpace(LocalPath) ? LocalPath : LocalRootPath;
        return string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(contentRootPath, "App_Data", "private-files")
            : configured;
    }
}

public sealed class ExportsOptions
{
    public const string SectionName = "Exports";

    public int RetentionDays { get; set; } = 7;
    public int MaxRows { get; set; } = 50000;
}
