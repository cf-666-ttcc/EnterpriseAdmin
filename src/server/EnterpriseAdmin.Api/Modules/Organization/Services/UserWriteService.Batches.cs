using System.Security.Cryptography;
using System.Text.Json;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

public sealed partial class UserWriteService
{
    public async Task<UserBatchPreview> PreviewBatchAsync(PreviewUserBatchCommand command, CancellationToken ct)
    {
        var owner = command.Owner;
        var input = command.Input;
        if (input.Ids.Length is 0 or > 100 || input.Ids.Distinct().Count() != input.Ids.Length ||
            input.Action is not ("transfer" or "enable" or "disable") ||
            (input.Action == "transfer" && input.DepartmentId == null))
            throw ApiException.BadRequest("BATCH_INPUT", "请明确选择 1 至 100 名用户、操作及调岗目标部门");
        var id = Guid.CreateVersion7();
        var rows = await ProcessBatchAsync(owner, id, input, null, "", ct);
        if (rows.All(r => r.Blocked == null))
        {
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            await _dbContext.Set<UserBatch>().Where(b => b.ExpiresAtUtc <= now).ExecuteDeleteAsync(ct);
            _dbContext.Add(new UserBatch
            {
                Id = id,
                OwnerId = owner,
                InputJson = JsonSerializer.Serialize(input),
                VersionsJson = JsonSerializer.Serialize(rows.ToDictionary(r => r.Id, r => r.Version)),
                ExpiresAtUtc = now.AddMinutes(30)
            });
            await _dbContext.SaveChangesAsync(ct);
        }
        return new(id, rows);
    }

    public Task ConfirmBatchAsync(ConfirmUserBatchCommand command, CancellationToken ct) =>
        PostgresRetry.ExecuteSerializableAsync(_dbContext, async token =>
        {
            var owner = command.Owner;
            var id = command.BatchId;
            var trace = command.TraceId;
            var now = _timeProvider.GetUtcNow().UtcDateTime;
            var batch = await _dbContext.Set<UserBatch>().SingleOrDefaultAsync(b => b.Id == id &&
                b.OwnerId == owner && b.ExpiresAtUtc > now, token)
                ?? throw ApiException.Conflict("BATCH_EXPIRED", "批次无效或已过期，请重新预览");
            var input = JsonSerializer.Deserialize<UserBatchInput>(batch.InputJson)!;
            var versions = JsonSerializer.Deserialize<Dictionary<Guid, string>>(batch.VersionsJson)!;
            await ProcessBatchAsync(owner, id, input, versions, trace, token);
            _dbContext.Remove(batch);
            await _dbContext.SaveChangesAsync(token);
        }, ct);

    private async Task<List<UserChange>> ProcessBatchAsync(Guid owner, Guid id, UserBatchInput input,
        Dictionary<Guid, string>? versions, string trace, CancellationToken ct)
    {
        var (actor, scope) = await _authScope.RequirePermissionWithContextAsync(new PermissionScopeQuery(owner, OrganizationModule.UsersManage), ct);
        var preview = versions == null;
        var targets = await LoadTargetsAsync(owner, scope, input.Ids, preview, ct);
        var request = new UpdateUserRequest(null, null, input.DepartmentId, input.PositionId, input.Reason);
        var assignment = input.Action == "transfer" ? await LoadAssignmentAsync(request, ct) : null;
        var rows = new List<UserChange>();
        foreach (var target in targets)
        {
            var (user, roles) = target;
            var userId = user.Id;
            var version = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                user.ConcurrencyStamp,
                user.UpdatedAtUtc,
                user.DepartmentId,
                user.PositionId,
                user.IsActive,
                user.DisplayName,
                Roles = roles.Order(StringComparer.Ordinal)
            })));
            if (versions != null && versions[userId] != version)
                throw ApiException.Conflict("BATCH_CONFLICT", $"{user.DisplayName} 已变更，整批未写入，请重新预览");
            var row = new UserChange(userId, user.DisplayName, user.Department?.Name, user.Position?.Name, roles, version, null);
            try
            {
                switch (input.Action)
                {
                    case "transfer":
                        await ApplyUpdateAsync(actor, scope, target, request, assignment!, trace, preview, id, ct);
                        break;
                    case "enable":
                        await ApplyEnableAsync(actor, target, trace, preview, ct);
                        break;
                    case "disable":
                        await ApplyDisableAsync(actor, target, trace, preview, ct);
                        break;
                }
            }
            catch (ApiException ex) when (preview)
            {
                row = row with { Blocked = ex.Code };
            }
            rows.Add(row);
        }
        if (preview && input.Action == "disable" && rows.Any(r => r.Roles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase)) &&
            !(await _identityRoles.GetActiveSystemAdminIdsAsync(ct)).Except(input.Ids).Any())
        {
            rows = rows.Select(r => r.Roles.Contains(SystemAdminRoleName, StringComparer.OrdinalIgnoreCase)
                ? r with { Blocked = "LAST_SYSTEM_ADMIN_PROTECTED" } : r).ToList();
        }
        return rows;
    }
}
