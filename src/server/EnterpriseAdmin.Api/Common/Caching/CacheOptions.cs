using System.ComponentModel.DataAnnotations;

namespace EnterpriseAdmin.Api.Common.Caching;

public sealed class CacheOptions : IValidatableObject
{
    public const string SectionName = "Cache";
    public const string InMemoryProvider = "InMemory";

    [Required]
    public string Provider { get; set; } = InMemoryProvider;

    [Range(1, 16384)]
    public int MemorySizeLimitMb { get; set; } = 128;

    [Range(1, 1440)]
    public int DefaultExpirationMinutes { get; set; } = 5;

    public Dictionary<string, int> RegionExpirations { get; set; } = new(StringComparer.Ordinal);

    public TimeSpan ResolveExpiration(string regionKey, TimeSpan? overrideExpiration = null)
    {
        if (overrideExpiration.HasValue && overrideExpiration.Value > TimeSpan.Zero)
        {
            return overrideExpiration.Value;
        }

        if (!string.IsNullOrWhiteSpace(regionKey)
            && RegionExpirations.TryGetValue(regionKey, out var minutes)
            && minutes > 0)
        {
            return TimeSpan.FromMinutes(minutes);
        }

        return TimeSpan.FromMinutes(Math.Clamp(DefaultExpirationMinutes, 1, 1440));
    }

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!string.Equals(Provider, InMemoryProvider, StringComparison.OrdinalIgnoreCase))
        {
            yield return new ValidationResult(
                $"Unsupported Cache:Provider '{Provider}'. Current single-instance build supports '{InMemoryProvider}'.",
                [nameof(Provider)]);
        }

        foreach (var (region, minutes) in RegionExpirations)
        {
            if (string.IsNullOrWhiteSpace(region))
            {
                yield return new ValidationResult(
                    "Cache:RegionExpirations cannot contain an empty region key.",
                    [nameof(RegionExpirations)]);
            }
            else if (minutes is < 1 or > 1440)
            {
                yield return new ValidationResult(
                    $"Cache:RegionExpirations:{region} must be between 1 and 1440 minutes.",
                    [nameof(RegionExpirations)]);
            }
        }
    }
}
