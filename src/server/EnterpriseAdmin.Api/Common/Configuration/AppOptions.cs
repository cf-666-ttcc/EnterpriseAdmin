using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Common.Configuration;

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public bool RequireHttpsMetadata { get; set; }
    public string? CookieSecurePolicy { get; set; }

    [Range(5, 1440)]
    public int IdleTimeoutMinutes { get; set; } = 480;

    [Range(1, 168)]
    public int AbsoluteTimeoutHours { get; set; } = 12;

    [Range(3, 20)]
    public int MaxFailedAccessAttempts { get; set; } = 5;

    [Range(1, 1440)]
    public int LockoutMinutes { get; set; } = 15;
}

public sealed class LimitsOptions
{
    public const string SectionName = "Limits";
    public const long UploadMultipartOverheadBytes = 256 * 1024; // 256 KB headroom for multipart boundaries & headers

    [Range(64 * 1024, 100L * 1024 * 1024)]
    public long MaxRequestBodyBytes { get; set; } = 1 * 1024 * 1024;

    [Range(1024, 500L * 1024 * 1024)]
    public long MaxUploadFileBytes { get; set; } = 10 * 1024 * 1024;

    public long EffectiveUploadRequestBodyLimitBytes =>
        checked((MaxUploadFileBytes > 0 ? MaxUploadFileBytes : 10L * 1024 * 1024) + UploadMultipartOverheadBytes);
}

public sealed class RateLimitingOptions
{
    public const string SectionName = "RateLimiting";

    [Range(1, 100)]
    public int HeavyConcurrency { get; set; } = 4;

    [Range(1, 100_000)]
    public int LoginPermitLimit { get; set; } = 10;

    [Range(1, 86_400)]
    public int LoginWindowSeconds { get; set; } = 60;

    [Range(1, 100_000)]
    public int ExportPermitLimit { get; set; } = 10;

    [Range(1, 86_400)]
    public int ExportWindowSeconds { get; set; } = 60;

    [Range(1, 100_000)]
    public int ImportPermitLimit { get; set; } = 10;

    [Range(1, 86_400)]
    public int ImportWindowSeconds { get; set; } = 60;

    [Range(1, 100_000)]
    public int ApiPermitLimit { get; set; } = 120;

    [Range(1, 86_400)]
    public int ApiWindowSeconds { get; set; } = 60;
}

public sealed class StorageOptions
{
    public const string SectionName = "Storage";

    [Required]
    public string Provider { get; set; } = "LocalPrivate";

    [Range(0, int.MaxValue)]
    public int MinFreeSpaceMb { get; set; } = 512;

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

public sealed class ObservabilityOptions : IValidatableObject
{
    public const string SectionName = "Observability";

    [Required]
    public string ServiceName { get; set; } = "EnterpriseAdmin.Api";

    public string? OtlpEndpoint { get; set; }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.IsNullOrWhiteSpace(OtlpEndpoint)
            && (!Uri.TryCreate(OtlpEndpoint, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)))
        {
            yield return new ValidationResult(
                $"Observability:OtlpEndpoint must be an absolute http/https URI, got '{OtlpEndpoint}'.",
                [nameof(OtlpEndpoint)]);
        }
    }
}

public sealed class TimeoutsOptions
{
    public const string SectionName = "Timeouts";

    [Range(1, 300)]
    public int DefaultSeconds { get; set; } = 30;
}
