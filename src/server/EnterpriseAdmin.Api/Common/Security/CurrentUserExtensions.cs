using System.Security.Claims;
using EnterpriseAdmin.Api.Common.Errors;

namespace EnterpriseAdmin.Api.Common.Security;

public static class CurrentUserExtensions
{
    public static Guid GetRequiredUserId(this ClaimsPrincipal principal)
    {
        var raw = principal.FindFirstValue(ClaimTypes.NameIdentifier);
        if (string.IsNullOrWhiteSpace(raw) || !Guid.TryParse(raw, out var userId))
        {
            throw ApiException.Unauthorized();
        }
        return userId;
    }
}
