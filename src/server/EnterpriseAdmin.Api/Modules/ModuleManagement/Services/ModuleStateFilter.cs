using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Modules;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EnterpriseAdmin.Api.Modules.ModuleManagement.Filters;

/// <summary>
/// Global MVC resource filter enforcing runtime module state on endpoints decorated with [ModuleOwner].
/// Disabled/ConfigError modules return 403 MODULE_DISABLED; Draining modules reject write HTTP methods with 409 MODULE_DRAINING.
/// </summary>
public sealed class ModuleStateFilter(IModuleStateProvider moduleStates) : IAsyncResourceFilter
{
    public async Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        var owner = context.ActionDescriptor.EndpointMetadata
            .OfType<ModuleOwnerAttribute>()
            .LastOrDefault();

        if (owner is null)
        {
            await next();
            return;
        }

        var ct = context.HttpContext.RequestAborted;
        ModuleRuntimeStatus status;
        ModuleRuntimeStatus desiredStatus;

        if (moduleStates is ModuleStateProvider concreteProvider
            && await concreteProvider.GetSnapshotAsync(owner.ModuleKey, ct) is { } snapshot)
        {
            status = snapshot.Status;
            desiredStatus = snapshot.DesiredStatus;
        }
        else
        {
            status = await moduleStates.GetStatusAsync(owner.ModuleKey, ct);
            desiredStatus = status == ModuleRuntimeStatus.Enabled
                ? ModuleRuntimeStatus.Enabled
                : ModuleRuntimeStatus.Disabled;
        }

        var isBlocked = status is ModuleRuntimeStatus.Disabled or ModuleRuntimeStatus.ConfigError
            || (status == ModuleRuntimeStatus.PendingRestart && desiredStatus == ModuleRuntimeStatus.Enabled);

        if (isBlocked)
        {
            var title = $"模块 {owner.ModuleKey} 当前已停用，无法访问该功能";
            if (context.HttpContext.User.Identity?.IsAuthenticated == true)
            {
                throw ApiException.Forbidden("MODULE_DISABLED", title);
            }

            var problem = GlobalExceptionHandler.CreateProblem(
                StatusCodes.Status403Forbidden,
                "MODULE_DISABLED",
                title,
                context.HttpContext.TraceIdentifier);
            context.Result = new ObjectResult(problem)
            {
                StatusCode = StatusCodes.Status403Forbidden,
                ContentTypes = { "application/problem+json" }
            };
            return;
        }

        if (status == ModuleRuntimeStatus.Draining && IsWriteMethod(context.HttpContext.Request.Method))
        {
            throw ApiException.Conflict(
                "MODULE_DRAINING",
                $"模块 {owner.ModuleKey} 正在停用排空中，已拒绝新的写入或提交请求");
        }

        await next();
    }

    private static bool IsWriteMethod(string method) =>
        !HttpMethods.IsGet(method)
        && !HttpMethods.IsHead(method)
        && !HttpMethods.IsOptions(method);
}
