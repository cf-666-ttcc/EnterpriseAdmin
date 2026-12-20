namespace EnterpriseAdmin.Api.Modules.System.Contracts;

public sealed record SiteDefaultsDto(
    string SiteName,
    string DefaultLocale,
    string DefaultTimezone,
    string DefaultDateFormat);

public sealed record SiteDefaultsWithBrandDto(
    SiteDefaultsDto Defaults,
    string BrandPrimaryColor);

/// <summary>
/// Stable read contract for modules that need registered system setting values.
/// Callers do not receive EF entities or access to the System module's DbContext.
/// </summary>
public interface ISystemSettingsReader
{
    string GetDefaultValue(string key, string fallback);

    Task<string> GetValueAsync(string key, CancellationToken ct);

    Task<string?> TryGetValueAsync(string key, CancellationToken ct);

    Task<SiteDefaultsDto> GetSiteDefaultsAsync(CancellationToken ct);

    Task<SiteDefaultsWithBrandDto> GetSiteDefaultsWithBrandAsync(CancellationToken ct);
}
