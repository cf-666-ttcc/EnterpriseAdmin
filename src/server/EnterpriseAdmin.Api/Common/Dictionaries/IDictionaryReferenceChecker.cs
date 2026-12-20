namespace EnterpriseAdmin.Api.Common.Dictionaries;

public sealed record DictionaryReferenceSummary(string ResourceType, string DisplayName, int Count);

/// <summary>
/// A domain module can report references to a dictionary value without depending on System's persistence model.
/// </summary>
public interface IDictionaryReferenceChecker
{
    string DictionaryCode { get; }

    Task<DictionaryReferenceSummary> CountReferencesAsync(string itemValue, CancellationToken ct);
}
