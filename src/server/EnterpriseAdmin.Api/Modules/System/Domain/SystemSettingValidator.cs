using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.System.Domain;

public sealed record SettingDefinition(
    string Key, string DefaultValue, string ValueType, string Description,
    Func<string, string?> Normalize, string ValidationMessage)
{
    public string Resolve(string? saved) => saved is null ? DefaultValue : Normalize(saved.Trim()) ?? DefaultValue;
}

// Modules register only non-sensitive parameters. The same rules govern reads and writes.
public sealed class SystemSettingValidator(IEnumerable<SettingDefinition> definitions)
{
    public const string SiteName = "SiteName";
    public const string DefaultTimezone = "DefaultTimezone";

    public IReadOnlyDictionary<string, SettingDefinition> Definitions { get; } = definitions
        .ToDictionary(definition => definition.Key, StringComparer.Ordinal);

    public string Validate(string key, string value)
    {
        if (!Definitions.TryGetValue(key, out var definition))
        {
            throw ApiException.BadRequest("SETTING_KEY_NOT_ALLOWED", $"不允许修改或未注册的系统参数：{key}");
        }

        return definition.Normalize(value?.Trim() ?? string.Empty)
            ?? throw ApiException.BadRequest("VALIDATION_ERROR", definition.ValidationMessage);
    }

    public async Task<string> GetValueAsync(AppDbContext db, string key, CancellationToken ct)
    {
        var saved = await db.SystemSettings.AsNoTracking()
            .Where(s => s.Key == key).Select(s => s.Value).SingleOrDefaultAsync(ct);
        return Definitions[key].Resolve(saved);
    }
}
