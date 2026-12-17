using System.ComponentModel.DataAnnotations;
using EnterpriseAdmin.Api.Modules.System.Contracts;

namespace EnterpriseAdmin.Api.Modules.System.Dtos;

public sealed record DictionaryItemDto(Guid Id, string Value, string Label, int SortOrder, bool IsActive, string RowVersion);
public sealed record DictionaryTypeDto(Guid Id, string Code, string Name, string? Description, bool IsActive, IReadOnlyList<DictionaryItemDto> Items);
public sealed record DictionaryItemReferencesDto(
    string DictionaryCode,
    string ItemValue,
    int ReferenceCount,
    string? Summary,
    IReadOnlyList<DictionaryReferenceSummary> Details);

public sealed record CreateDictionaryRequest(
    [Required] [MaxLength(64)] string Code,
    [Required] [MaxLength(100)] string Name,
    [MaxLength(300)] string? Description);

public sealed record CreateDictionaryItemRequest(
    [Required] [MaxLength(64)] string Value,
    [Required] [MaxLength(100)] string Label,
    int SortOrder = 0,
    bool IsActive = true);

public sealed record UpdateDictionaryItemRequest(
    [MaxLength(100)] string? Label,
    int? SortOrder,
    bool? IsActive,
    [Required] string RowVersion);
