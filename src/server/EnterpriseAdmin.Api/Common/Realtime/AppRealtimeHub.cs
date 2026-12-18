using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace EnterpriseAdmin.Api.Common.Realtime;

/// <summary>
/// Shared authenticated SignalR hub used across all modules for server-to-client realtime push.
/// Cookie authentication populates <see cref="HubCallerContext.UserIdentifier"/> from ClaimTypes.NameIdentifier.
/// </summary>
[Authorize]
public sealed class AppRealtimeHub : Hub
{
}
