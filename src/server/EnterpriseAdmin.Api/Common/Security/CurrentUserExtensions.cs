using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Common.Security;

public static class CurrentUserExtensions
{
    public const string SessionIdClaimType = "sid";

    public static bool TryGetUserId(this ClaimsPrincipal principal, out Guid userId)
    {
        var raw = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(raw))
        {
            userId = Guid.Empty;
            return false;
        }
        return Guid.TryParse(raw, out userId);
    }

    public static bool TryGetSessionId(this ClaimsPrincipal principal, out Guid sessionId)
    {
        var raw = principal.FindFirstValue(SessionIdClaimType);
        if (string.IsNullOrWhiteSpace(raw))
        {
            sessionId = Guid.Empty;
            return false;
        }
        return Guid.TryParse(raw, out sessionId);
    }

    public static Guid GetRequiredUserId(this ClaimsPrincipal principal)
    {
        if (!principal.TryGetUserId(out var userId))
        {
            throw ApiException.Unauthorized();
        }
        return userId;
    }
}
