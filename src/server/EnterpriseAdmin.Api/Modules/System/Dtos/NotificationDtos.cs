using EnterpriseAdmin.Api.Common.Models;
using EnterpriseAdmin.Api.Modules.System.Contracts;

namespace EnterpriseAdmin.Api.Modules.System.Dtos;

public sealed record NotificationDto(
    Guid Id,
    string Title,
    string? MessageKey,
    Dictionary<string, string> MessageParams,
    string? LinkUrl,
    bool IsRead,
    DateTime CreatedAtUtc,
    DateTime? ReadAtUtc,
    bool PendingAcknowledgement);

public sealed record UnreadCountDto(int Count, int PendingAcknowledgement);

public sealed record NotificationListQuery(
    int? Page = null,
    int? PageSize = null,
    bool? UnreadOnly = null,
    string? Cursor = null,
    string? Filter = null);

