namespace EnterpriseAdmin.Api.Modules.Organization.Contracts;

/// <summary>
/// Reads category labels from the shared dictionary catalog without exposing System's EF model.
/// </summary>
public interface IPositionCategoryReader
{
    Task<string?> GetActiveLabelAsync(string dictionaryCode, string value, CancellationToken ct);

    Task<IReadOnlyDictionary<string, string>> GetLabelsAsync(
        string dictionaryCode,
        IReadOnlyCollection<string> values,
        CancellationToken ct);
}
