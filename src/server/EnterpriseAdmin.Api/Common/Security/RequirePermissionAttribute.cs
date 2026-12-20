using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EnterpriseAdmin.Api.Common.Security;

[AttributeUsage(AttributeTargets.Method)]
public sealed class RequirePermissionAttribute(params string[] codes) : Attribute, IAsyncAuthorizationFilter
{
    public IReadOnlyList<string> Codes { get; } = codes;

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        var http = context.HttpContext;
        var scope = http.RequestServices.GetRequiredService<IAuthorizationScopeService>();
        await scope.RequireAnyPermissionWithContextAsync(new AnyPermissionQuery(http.User.GetRequiredUserId(), Codes), http.RequestAborted);
    }
}
