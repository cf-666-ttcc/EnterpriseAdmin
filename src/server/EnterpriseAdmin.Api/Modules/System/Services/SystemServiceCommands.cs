using EnterpriseAdmin.Api.Modules.System.Dtos;

namespace EnterpriseAdmin.Api.Modules.System.Services;

public sealed record DictionaryLookupQuery(string Code, bool IncludeInactive = false);

public sealed record CreateDictionaryCommand(Guid UserId, string TraceId, CreateDictionaryRequest Request);

public sealed record AddDictionaryItemCommand(
    Guid UserId,
    string TraceId,
    string Code,
    CreateDictionaryItemRequest Request);

public sealed record UpdateDictionaryItemCommand(
    Guid UserId,
    string TraceId,
    string Code,
    Guid ItemId,
    UpdateDictionaryItemRequest Request);

public sealed record DictionaryItemReferencesQuery(Guid UserId, string Code, Guid ItemId);

public sealed record UpdateSettingsCommand(Guid UserId, UpdateSettingsRequest? Request, string TraceId);

public sealed record PatchSettingGroupCommand(
    Guid UserId,
    string Group,
    PatchSettingGroupRequest? Request,
    string TraceId);

public sealed record SettingHistoryCommand(Guid UserId, string? Group, int? Page, int? PageSize);

public sealed record RestoreSettingRevisionCommand(
    Guid UserId,
    Guid RevisionId,
    RestoreSettingRevisionRequest? Request,
    string TraceId);
