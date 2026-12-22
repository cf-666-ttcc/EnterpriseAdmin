using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using Hangfire;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.Extensions.Options;
using Scalar.AspNetCore;

namespace EnterpriseAdmin.Api.Common.Extensions;

public static class WebApplicationExtensions
{
    private static bool IsOpenApiEnabled(WebApplication app) =>
        app.Configuration.GetValue<bool?>("OpenApi:Enabled") ?? app.Environment.IsDevelopment();

    public static WebApplication UseEnterpriseAdminPipeline(this WebApplication app)
    {
        var reverseProxyEnabled = app.Configuration.GetValue("ReverseProxy:Enabled", false);
        if (reverseProxyEnabled)
        {
            app.UseForwardedHeaders();
        }

        app.UseMiddleware<CorrelationIdMiddleware>();
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.TryAdd("X-Content-Type-Options", "nosniff");
                headers.TryAdd("X-Frame-Options", "DENY");
                headers.TryAdd("Referrer-Policy", "strict-origin-when-cross-origin");
                headers.TryAdd("Permissions-Policy", "camera=(), microphone=(), geolocation=()");
                var hangfirePath = app.Services.GetRequiredService<IOptions<HangfireOptions>>().Value.DashboardPath;
                if (!(IsOpenApiEnabled(app) && context.Request.Path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase))
                    && !context.Request.Path.StartsWithSegments(hangfirePath, StringComparison.OrdinalIgnoreCase))
                {
                    headers.TryAdd(
                        "Content-Security-Policy",
                        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; connect-src 'self' ws: wss:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'");
                }
                return Task.CompletedTask;
            });
            await next();
        });
        app.UseMiddleware<RequestMetricsMiddleware>();
        EnterpriseAdmin.Api.Modules.Logging.LoggingHostExtensions.UseLoggingAccessCapture(app);
        app.UseExceptionHandler();

        app.UseStatusCodePages(async statusCodeContext =>
        {
            var ctx = statusCodeContext.HttpContext;
            if (!ctx.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                || ctx.Response.HasStarted)
            {
                return;
            }

            var status = ctx.Response.StatusCode;
            var (code, title) = status switch
            {
                StatusCodes.Status401Unauthorized => ("UNAUTHORIZED", "未登录或会话已失效"),
                StatusCodes.Status403Forbidden => ("FORBIDDEN", "无权执行此操作"),
                StatusCodes.Status404NotFound => ("ENDPOINT_NOT_FOUND", "请求的接口不存在"),
                StatusCodes.Status405MethodNotAllowed => ("METHOD_NOT_ALLOWED", "不支持的请求方法"),
                _ => ("HTTP_ERROR", "请求处理失败")
            };

            var problem = GlobalExceptionHandler.CreateProblem(status, code, title, ctx.TraceIdentifier);
            await ctx.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json; charset=utf-8", cancellationToken: ctx.RequestAborted);
        });

        if (!app.Environment.IsDevelopment())
        {
            app.UseHsts();
            if (app.Configuration.GetValue("Security:EnableHttpsRedirection", false))
            {
                app.UseHttpsRedirection();
            }
        }

        app.UseRouting();
        app.UseWhen(
            ctx => !ctx.Request.Path.StartsWithSegments("/api/v1/auth", StringComparison.OrdinalIgnoreCase)
                && !(ctx.Request.Path.StartsWithSegments("/api/v1/agents", StringComparison.OrdinalIgnoreCase)
                    && ctx.Request.Path.Value?.EndsWith("/stream", StringComparison.OrdinalIgnoreCase) == true),
            branch => branch.UseResponseCompression());
        app.UseStaticFiles();
        app.UseAuthentication();
        app.UseAuthorization();
        app.UseRateLimiter();
        app.UseRequestTimeouts();
        app.UseMiddleware<CsrfValidationMiddleware>();
        app.UseMiddleware<IpAllowlistMiddleware>();
        app.UseMiddleware<MaintenanceModeMiddleware>();
        app.UseMiddleware<MustChangePasswordMiddleware>();

        return app;
    }

    public static WebApplication MapEnterpriseAdminEndpoints(this WebApplication app)
    {
        if (IsOpenApiEnabled(app))
        {
            app.MapOpenApi("/openapi/v1.json");
            app.MapScalarApiReference("/scalar", options =>
            {
                options.Title = "EnterpriseAdmin API";
                options.OpenApiRoutePattern = "/openapi/v1.json";
            });
        }

        app.MapHealthChecks("/health/live", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("live")
        });

        app.MapHealthChecks("/health/ready", new HealthCheckOptions
        {
            Predicate = check => check.Tags.Contains("ready")
        }).RequireRateLimiting("health");

        // Apply default "api" rate limit ONLY to controller endpoints that do NOT declare a more specific
        // [EnableRateLimiting(...)] or [DisableRateLimiting] attribute (preserves login/export/import 10/min limits).
        app.MapControllers().Add(endpointBuilder =>
        {
            var hasExplicitRateLimit = endpointBuilder.Metadata.Any(m =>
                m is EnableRateLimitingAttribute or DisableRateLimitingAttribute);
            if (!hasExplicitRateLimit)
            {
                endpointBuilder.Metadata.Add(new EnableRateLimitingAttribute("api"));
            }
        });

        var hangfirePath = app.Services.GetRequiredService<IOptions<HangfireOptions>>().Value.DashboardPath;
        app.MapHangfireDashboard(hangfirePath, new DashboardOptions
        {
            Authorization = [new HangfireDashboardAuthFilter()],
            AppPath = "/"
        });

        app.MapEnterpriseAdminRealtime();
        app.MapStaticAssets();

        var indexFile = Path.Combine(
            app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"),
            "index.html");

        app.MapFallback(async context =>
        {
            if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method))
            {
                context.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
                return;
            }

            if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments(RealtimeHubConstants.HubPath, StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments(hangfirePath, StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase)
                || context.Request.Path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            if (!File.Exists(indexFile))
            {
                context.Response.StatusCode = StatusCodes.Status404NotFound;
                return;
            }

            context.Response.Headers.CacheControl = "no-cache, no-store, must-revalidate";
            context.Response.ContentType = "text/html; charset=utf-8";
            await context.Response.SendFileAsync(indexFile, context.RequestAborted);
        });

        return app;
    }
}
