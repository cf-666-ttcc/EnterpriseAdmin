namespace EnterpriseAdmin.Api.Modules.System.Contracts;

public sealed record DictionaryReferenceSummary(string ResourceType, string DisplayName, int Count);

public interface IDictionaryReferenceChecker
{
    string DictionaryCode { get; }
    Task<DictionaryReferenceSummary> CountReferencesAsync(string itemValue, CancellationToken ct);
}
