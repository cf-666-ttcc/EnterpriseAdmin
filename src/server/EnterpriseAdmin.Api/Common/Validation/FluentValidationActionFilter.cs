using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Extensions;
using FluentValidation;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace EnterpriseAdmin.Api.Common.Validation;

/// <summary>
/// Executes registered FluentValidation validators for bound controller arguments and
/// returns the unified RFC 9457 ProblemDetails payload with VALIDATION_ERROR.
/// </summary>
public sealed class FluentValidationActionFilter : IAsyncActionFilter
{
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        var services = context.HttpContext.RequestServices;
        var ct = context.HttpContext.RequestAborted;

        foreach (var argument in context.ActionArguments.Values)
        {
            if (argument is null)
            {
                continue;
            }

            var validatorType = typeof(IValidator<>).MakeGenericType(argument.GetType());
            if (services.GetService(validatorType) is not IValidator validator)
            {
                continue;
            }

            var result = await validator.ValidateAsync(new ValidationContext<object>(argument), ct);
            if (result.IsValid)
            {
                continue;
            }

            foreach (var failure in result.Errors)
            {
                var key = EnterpriseAdmin.Api.Common.Extensions.ServiceCollectionExtensions.ToCamelCasePath(failure.PropertyName);
                if (!errors.TryGetValue(key, out var messages))
                {
                    messages = [];
                    errors[key] = messages;
                }

                var msg = string.IsNullOrWhiteSpace(failure.ErrorMessage) ? "字段值无效" : failure.ErrorMessage;
                if (!messages.Contains(msg, StringComparer.Ordinal))
                {
                    messages.Add(msg);
                }
            }
        }

        if (errors.Count > 0)
        {
            var finalized = errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
            var problem = GlobalExceptionHandler.CreateProblem(
                StatusCodes.Status400BadRequest,
                "VALIDATION_ERROR",
                "请求参数校验失败",
                context.HttpContext.TraceIdentifier,
                errors: finalized);

            context.Result = new BadRequestObjectResult(problem)
            {
                ContentTypes = { "application/problem+json" }
            };
            return;
        }

        await next();
    }
}
