using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Security;
using EnterpriseAdmin.Api.Common.Authorization;
using EnterpriseAdmin.Api.Common.Identity;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.Api.Modules.Organization.Services;

/// <summary>Owns the user batch preview/confirmation workflow; single-user lifecycle commands live in UserLifecycleService.</summary>
public sealed partial class UserWriteService
{
    internal const string SystemAdminRoleName = "SystemAdmin";

    private readonly AppDbContext _dbContext;
    private readonly IAuthorizationScopeService _authScope;
    private readonly IIdentityRoleReader _identityRoles;
    private readonly TimeProvider _timeProvider;
    private readonly UserLifecycleService _lifecycle;

    public UserWriteService(
        AppDbContext dbContext,
        IAuthorizationScopeService authScope,
        IIdentityRoleReader identityRoles,
        TimeProvider timeProvider,
        UserLifecycleService lifecycle)
    {
        _dbContext = dbContext;
        _authScope = authScope;
        _identityRoles = identityRoles;
        _timeProvider = timeProvider;
        _lifecycle = lifecycle;
    }

    private Task<List<UserLifecycleService.Target>> LoadTargetsAsync(
        Guid owner,
        EffectiveDataScope scope,
        Guid[] ids,
        bool preview,
        CancellationToken ct) =>
        _lifecycle.LoadTargetsAsync(owner, scope, ids, preview, ct);

    private Task<UserLifecycleService.Assignment> LoadAssignmentAsync(UpdateUserRequest request, CancellationToken ct) =>
        _lifecycle.LoadAssignmentAsync(request, ct);

    private Task<UserSummaryDto> ApplyUpdateAsync(
        UserAuthContext actor,
        EffectiveDataScope manageScope,
        UserLifecycleService.Target target,
        UpdateUserRequest request,
        UserLifecycleService.Assignment assignment,
        string traceId,
        bool preview,
        Guid? batchId,
        CancellationToken token) =>
        _lifecycle.ApplyUpdateAsync(actor, manageScope, target, request, assignment, traceId, preview, batchId, token);

    private Task ApplyDisableAsync(UserAuthContext actor, UserLifecycleService.Target target, string traceId, bool preview, CancellationToken token) =>
        _lifecycle.ApplyDisableAsync(actor, target, traceId, preview, token);

    private Task ApplyEnableAsync(UserAuthContext actor, UserLifecycleService.Target target, string traceId, bool preview, CancellationToken token) =>
        _lifecycle.ApplyEnableAsync(actor, target, traceId, preview, token);
}
