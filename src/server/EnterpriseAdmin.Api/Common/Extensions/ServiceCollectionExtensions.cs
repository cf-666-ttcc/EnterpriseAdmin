using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Organization.Services;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace EnterpriseAdmin.Api.Common.Extensions;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddEnterpriseAdminCore(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));
        services.Configure<LimitsOptions>(configuration.GetSection(LimitsOptions.SectionName));
        services.Configure<RateLimitingOptions>(configuration.GetSection(RateLimitingOptions.SectionName));
        services.Configure<StorageOptions>(configuration.GetSection(StorageOptions.SectionName));
        services.Configure<ExportsOptions>(configuration.GetSection(ExportsOptions.SectionName));

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? (environment.IsDevelopment()
                ? "Host=localhost;Port=5432;Database=enterprise_admin_dev;Username=ea_dev_user;Password=CHANGE_ME_LOCAL_DEV_ONLY"
                : null);

        var dataProtectionKeysDir = configuration["DataProtection:KeysDirectory"]
            ?? configuration["DataProtection:KeysPath"]
            ?? configuration["DATA_PROTECTION_KEYS_DIR"];
        var dataProtectionAppName = configuration["DataProtection:ApplicationName"];
        if (string.IsNullOrWhiteSpace(dataProtectionAppName))
        {
            dataProtectionAppName = "EnterpriseAdmin";
        }

        // Fail-Fast in Staging and Production (all non-Development environments)
        StartupConfigValidator.Validate(connectionString, !environment.IsDevelopment(), dataProtectionKeysDir);

        if (!string.IsNullOrWhiteSpace(dataProtectionKeysDir))
        {
            Directory.CreateDirectory(dataProtectionKeysDir);
            services.AddDataProtection()
                .SetApplicationName(dataProtectionAppName)
                .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysDir));
        }

        services.AddMemoryCache();
        services.AddDbContext<AppDbContext>(options => options.UseNpgsql(connectionString));

        AddIdentityAndAuth(services, configuration, environment);
        AddControllersAndValidation(services);
        AddRateLimitingPolicies(services, configuration);
        AddForwardedHeadersConfig(services, configuration);

        services.AddProblemDetails();
        services.AddExceptionHandler<GlobalExceptionHandler>();
        // Describe JSON numbers as written, without changing MVC's input parsing.
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
        services.AddOpenApi();

        services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
            .AddCheck<DatabaseReadinessHealthCheck>("postgres", tags: ["ready"])
            .AddCheck<FileStorageHealthCheck>("file_storage", tags: ["ready"]);

        return services;
    }

    public static IServiceCollection AddEnterpriseAdminModules(this IServiceCollection services)
    {
        services.AddSingleton<AppMetrics>();
        services.AddSingleton<IFileStorage, LocalFileStorage>();
        services.AddHostedService<JobWorkerService>();
        services.AddScoped<IAuthorizationScopeService, AuthorizationScopeService>();
        services.AddScoped<IMenuAuthorizationService, MenuAuthorizationService>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<IExpenseService, ExpenseService>();
        services.AddScoped<ExpenseService>();
        services.AddScoped<UserWriteService>();
        services.AddScoped<RoleGrantService>();
        return services;
    }

    private static void AddIdentityAndAuth(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var authOptions = configuration.GetSection(AuthOptions.SectionName).Get<AuthOptions>() ?? new AuthOptions();
        var maxFailedAttempts = Math.Clamp(authOptions.MaxFailedAccessAttempts, 3, 20);
        var lockoutMinutes = Math.Clamp(authOptions.LockoutMinutes, 1, 1440);
        var idleTimeoutMinutes = Math.Clamp(authOptions.IdleTimeoutMinutes, 5, 1440);
        var absoluteTimeoutHours = Math.Clamp(authOptions.AbsoluteTimeoutHours, 1, 168);

        var securePolicy = environment.IsDevelopment()
            ? (Enum.TryParse<CookieSecurePolicy>(authOptions.CookieSecurePolicy, ignoreCase: true, out var parsedPolicy)
                ? parsedPolicy
                : CookieSecurePolicy.SameAsRequest)
            : CookieSecurePolicy.Always;

        services
            .AddIdentity<ApplicationUser, ApplicationRole>(options =>
            {
                options.Password.RequireDigit = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredLength = 8;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = maxFailedAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(lockoutMinutes);

                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        services.ConfigureApplicationCookie(options =>
        {
            options.Cookie.Name = environment.IsDevelopment()
                ? "EnterpriseAdmin.Session"
                : "__Host-EnterpriseAdmin.Session";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = securePolicy;
            options.ExpireTimeSpan = TimeSpan.FromMinutes(idleTimeoutMinutes);
            options.SlidingExpiration = true;

            var existingOnValidatePrincipal = options.Events.OnValidatePrincipal;
            options.Events.OnValidatePrincipal = async ctx =>
            {
                if (existingOnValidatePrincipal is not null)
                {
                    await existingOnValidatePrincipal(ctx);
                }

                if (ctx.Principal is null)
                {
                    return;
                }

                // Enforce absolute session timeout regardless of sliding expiration activity
                if (ctx.Properties.IssuedUtc.HasValue
                    && DateTimeOffset.UtcNow - ctx.Properties.IssuedUtc.Value > TimeSpan.FromHours(absoluteTimeoutHours))
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                }
            };

            options.Events.OnRedirectToLogin = async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
                var problem = GlobalExceptionHandler.CreateProblem(
                    StatusCodes.Status401Unauthorized, "UNAUTHORIZED", "未登录或会话已失效", ctx.HttpContext.TraceIdentifier);
                await ctx.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json; charset=utf-8", cancellationToken: ctx.HttpContext.RequestAborted);
            };
            options.Events.OnRedirectToAccessDenied = async ctx =>
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                var problem = GlobalExceptionHandler.CreateProblem(
                    StatusCodes.Status403Forbidden, "FORBIDDEN", "无权执行此操作", ctx.HttpContext.TraceIdentifier);
                await ctx.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json; charset=utf-8", cancellationToken: ctx.HttpContext.RequestAborted);
            };
        });

        // Immediate security stamp validation for revoked sessions / disabled accounts
        services.Configure<SecurityStampValidatorOptions>(options =>
        {
            options.ValidationInterval = TimeSpan.Zero;
        });

        services.AddAntiforgery(options =>
        {
            options.HeaderName = "X-CSRF-TOKEN";
            options.Cookie.Name = environment.IsDevelopment()
                ? "EnterpriseAdmin.Csrf"
                : "__Host-EnterpriseAdmin.Csrf";
            options.Cookie.HttpOnly = true;
            options.Cookie.SameSite = SameSiteMode.Lax;
            options.Cookie.SecurePolicy = securePolicy;
        });
    }

    private static void AddControllersAndValidation(IServiceCollection services)
    {
        services
            .AddControllers()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            })
            .ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = context =>
                {
                    var errors = new Dictionary<string, List<string>>(StringComparer.Ordinal);
                    foreach (var kv in context.ModelState.Where(x => x.Value?.Errors.Count > 0))
                    {
                        var normalizedKey = ToCamelCasePath(kv.Key);
                        if (!errors.TryGetValue(normalizedKey, out var messages))
                        {
                            messages = [];
                            errors[normalizedKey] = messages;
                        }

                        foreach (var err in kv.Value!.Errors)
                        {
                            messages.Add(string.IsNullOrWhiteSpace(err.ErrorMessage) ? "字段值无效" : err.ErrorMessage);
                        }
                    }

                    var finalized = errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);
                    var problem = GlobalExceptionHandler.CreateProblem(
                        StatusCodes.Status400BadRequest,
                        "VALIDATION_ERROR",
                        "请求参数校验失败",
                        context.HttpContext.TraceIdentifier,
                        errors: finalized);

                    return new BadRequestObjectResult(problem)
                    {
                        ContentTypes = { "application/problem+json" }
                    };
                };
            });
    }

    private static void AddRateLimitingPolicies(IServiceCollection services, IConfiguration configuration)
    {
        var rl = configuration.GetSection(RateLimitingOptions.SectionName).Get<RateLimitingOptions>()
            ?? new RateLimitingOptions();

        var loginPermit = Math.Max(1, rl.LoginPermitLimit);
        var loginWindow = TimeSpan.FromSeconds(Math.Max(1, rl.LoginWindowSeconds));
        var exportPermit = Math.Max(1, rl.ExportPermitLimit);
        var exportWindow = TimeSpan.FromSeconds(Math.Max(1, rl.ExportWindowSeconds));
        var importPermit = Math.Max(1, rl.ImportPermitLimit);
        var importWindow = TimeSpan.FromSeconds(Math.Max(1, rl.ImportWindowSeconds));
        var apiPermit = Math.Max(1, rl.ApiPermitLimit);
        var apiWindow = TimeSpan.FromSeconds(Math.Max(1, rl.ApiWindowSeconds));

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, token) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
                }
                var problem = GlobalExceptionHandler.CreateProblem(
                    StatusCodes.Status429TooManyRequests,
                    "RATE_LIMITED",
                    "请求过于频繁，请稍后再试",
                    context.HttpContext.TraceIdentifier);
                await context.HttpContext.Response.WriteAsJsonAsync(problem, options: null, contentType: "application/problem+json; charset=utf-8", cancellationToken: token);
            };

            static string ResolveUserOrIpPartition(HttpContext httpContext) =>
                httpContext.User.Identity?.IsAuthenticated == true
                    ? $"user:{httpContext.User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? httpContext.User.Identity.Name ?? "auth"}"
                    : $"ip:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}";

            options.AddPolicy("login", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"login:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = loginPermit,
                        Window = loginWindow,
                        QueueLimit = 0
                    }));

            options.AddPolicy("export", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"export:{ResolveUserOrIpPartition(httpContext)}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = exportPermit,
                        Window = exportWindow,
                        QueueLimit = 0
                    }));

            options.AddPolicy("import", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"import:{ResolveUserOrIpPartition(httpContext)}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = importPermit,
                        Window = importWindow,
                        QueueLimit = 0
                    }));

            options.AddPolicy("api", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"api:{ResolveUserOrIpPartition(httpContext)}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = apiPermit,
                        Window = apiWindow,
                        QueueLimit = 0
                    }));

            options.AddPolicy("health", httpContext =>
                RateLimitPartition.GetFixedWindowLimiter(
                    partitionKey: $"health:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    factory: _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0
                    }));
        });
    }

    private static void AddForwardedHeadersConfig(IServiceCollection services, IConfiguration configuration)
    {
        var reverseProxyEnabled = configuration.GetValue("ReverseProxy:Enabled", false);
        services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 2;

            if (!reverseProxyEnabled)
            {
                return;
            }

            var proxies = configuration["ReverseProxy:KnownProxies"];
            if (!string.IsNullOrWhiteSpace(proxies))
            {
                foreach (var rawIp in proxies.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    if (IPAddress.TryParse(rawIp, out var ip))
                    {
                        options.KnownProxies.Add(ip);
                    }
                    else
                    {
                        throw new InvalidOperationException($"Invalid IP address in ReverseProxy:KnownProxies: '{rawIp}'.");
                    }
                }
            }

            var networks = configuration["ReverseProxy:KnownNetworks"];
            if (!string.IsNullOrWhiteSpace(networks))
            {
                foreach (var rawCidr in networks.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var parts = rawCidr.Split('/', StringSplitOptions.TrimEntries);
                    if (parts.Length == 2
                        && IPAddress.TryParse(parts[0], out var prefix)
                        && int.TryParse(parts[1], out var prefixLen)
                        && prefixLen >= 0
                        && prefixLen <= (prefix.AddressFamily == AddressFamily.InterNetwork ? 32 : 128))
                    {
                        options.KnownIPNetworks.Add(new System.Net.IPNetwork(prefix, prefixLen));
                    }
                    else
                    {
                        throw new InvalidOperationException($"Invalid CIDR entry in ReverseProxy:KnownNetworks: '{rawCidr}'.");
                    }
                }
            }
        });
    }

    public static string ToCamelCasePath(string key)
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return string.Empty;
        }

        var segments = key.Split('.');
        for (var i = 0; i < segments.Length; i++)
        {
            if (segments[i].Length > 0)
            {
                segments[i] = JsonNamingPolicy.CamelCase.ConvertName(segments[i]);
            }
        }
        return string.Join('.', segments);
    }
}
