using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Common.Security;

public static class CurrentUserExtensions
{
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

    public static Guid GetRequiredUserId(this ClaimsPrincipal principal)
    {
        if (!principal.TryGetUserId(out var userId))
        {
            throw ApiException.Unauthorized();
        }
        return userId;
    }
}
