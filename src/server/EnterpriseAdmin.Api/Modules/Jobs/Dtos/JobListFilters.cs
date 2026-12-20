namespace EnterpriseAdmin.Api.Modules.Jobs.Dtos;

public sealed record JobListFilters(
    int? Page = null,
    int? PageSize = null,
    string? Cursor = null,
    string? JobType = null,
    string? Status = null,
    DateTime? FromUtc = null,
    DateTime? ToUtc = null);
