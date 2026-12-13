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
