namespace EnterpriseAdmin.Api.Common.Errors;

/// <summary>
/// Marker interface allowing entities to declare domain-specific 409 concurrency conflict metadata
/// without coupling GlobalExceptionHandler to concrete module entity types.
/// </summary>
public interface IConcurrencyConflictEntity
{
    string ConcurrencyErrorCode { get; }
    string ConcurrencyErrorTitle { get; }
    string ConcurrencyErrorDetail { get; }
}

public interface IVersionedEntity : IConcurrencyConflictEntity
{
    Guid RowVersion { get; set; }
    DateTime UpdatedAtUtc { get; set; }
}

public static class EntityVersionExtensions
{
    public static void CheckVersion(this IVersionedEntity entity, string? expected)
    {
        if (!Guid.TryParse(expected, out var version) || version != entity.RowVersion)
            throw ApiException.Conflict(entity.ConcurrencyErrorCode, entity.ConcurrencyErrorTitle);
    }
}
