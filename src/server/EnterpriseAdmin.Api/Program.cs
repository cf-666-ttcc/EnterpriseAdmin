using System.Text.Json;
using System.Threading.RateLimiting;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.Middleware;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Audit.Services;
using EnterpriseAdmin.Api.Modules.Expenses.Services;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

var builder = WebApplication.CreateBuilder(args);

// Structured JSON logging (never logs request bodies, cookies, or authorization headers)
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole(options =>
{
    options.IncludeScopes = true;
    options.TimestampFormat = "yyyy-MM-ddTHH:mm:ss.fffZ";
    options.UseUtcTimestamp = true;
});

// Request size limit (default 1 MB for JSON APIs)
builder.WebHost.ConfigureKestrel(options =>
{
    options.Limits.MaxRequestBodySize = 1 * 1024 * 1024;
});

// Database (EF Core + Npgsql) + Startup Fail-Fast validation
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? Environment.GetEnvironmentVariable("ConnectionStrings__DefaultConnection")
    ?? (builder.Environment.IsDevelopment()
        ? "Host=localhost;Port=5432;Database=enterprise_admin;Username=postgres;Password=dev_only_change_me"
        : null);

var dataProtectionKeysDir = builder.Configuration["DataProtection:KeysDirectory"]
    ?? Environment.GetEnvironmentVariable("DATA_PROTECTION_KEYS_DIR");

StartupConfigValidator.Validate(connectionString, builder.Environment.IsProduction(), dataProtectionKeysDir);

if (!string.IsNullOrWhiteSpace(dataProtectionKeysDir))
{
    Directory.CreateDirectory(dataProtectionKeysDir);
    builder.Services.AddDataProtection()
        .SetApplicationName("EnterpriseAdmin")
        .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionKeysDir));
}

builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseNpgsql(connectionString));

// ASP.NET Core Identity + Cookie Authentication
builder.Services
    .AddIdentity<ApplicationUser, ApplicationRole>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredLength = 8;

        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);

        options.User.RequireUniqueEmail = true;
    })
    .AddEntityFrameworkStores<AppDbContext>()
    .AddDefaultTokenProviders();

builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = "__Host-EnterpriseAdmin.Session";
    if (builder.Environment.IsDevelopment())
    {
        options.Cookie.Name = "EnterpriseAdmin.Session";
    }
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.ExpireTimeSpan = TimeSpan.FromHours(8);
    options.SlidingExpiration = true;

    // Never redirect API calls to HTML login page; return ProblemDetails JSON
    options.Events.OnRedirectToLogin = async ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
        ctx.Response.ContentType = "application/problem+json; charset=utf-8";
        var problem = GlobalExceptionHandler.CreateProblem(
            StatusCodes.Status401Unauthorized, "UNAUTHORIZED", "未登录或会话已失效", ctx.HttpContext.TraceIdentifier);
        await ctx.Response.WriteAsJsonAsync(problem);
    };
    options.Events.OnRedirectToAccessDenied = async ctx =>
    {
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        ctx.Response.ContentType = "application/problem+json; charset=utf-8";
        var problem = GlobalExceptionHandler.CreateProblem(
            StatusCodes.Status403Forbidden, "FORBIDDEN", "无权执行此操作", ctx.HttpContext.TraceIdentifier);
        await ctx.Response.WriteAsJsonAsync(problem);
    };
});

// Immediate security stamp validation for revoked sessions / disabled accounts
builder.Services.Configure<SecurityStampValidatorOptions>(options =>
{
    options.ValidationInterval = TimeSpan.Zero;
});

// CSRF Protection
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "EnterpriseAdmin.Csrf";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Lax;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
});

// ProblemDetails & Global Exception Handling
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

// Controllers & Uniform Validation ProblemDetails
builder.Services
    .AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    })
    .ConfigureApiBehaviorOptions(options =>
    {
        options.InvalidModelStateResponseFactory = context =>
        {
            var errors = context.ModelState
                .Where(kv => kv.Value?.Errors.Count > 0)
                .ToDictionary(
                    kv => JsonNamingPolicy.CamelCase.ConvertName(kv.Key),
                    kv => kv.Value!.Errors.Select(e => string.IsNullOrWhiteSpace(e.ErrorMessage) ? "字段值无效" : e.ErrorMessage).ToArray());

            var problem = GlobalExceptionHandler.CreateProblem(
                StatusCodes.Status400BadRequest,
                "VALIDATION_ERROR",
                "请求参数校验失败",
                context.HttpContext.TraceIdentifier,
                errors: errors);

            return new BadRequestObjectResult(problem)
            {
                ContentTypes = { "application/problem+json" }
            };
        };
    });

// Rate Limiting (login brute-force protection + general API limiter)
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (context, token) =>
    {
        if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
        {
            context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString();
        }
        context.HttpContext.Response.ContentType = "application/problem+json; charset=utf-8";
        var problem = GlobalExceptionHandler.CreateProblem(
            StatusCodes.Status429TooManyRequests,
            "RATE_LIMITED",
            "请求过于频繁，请稍后再试",
            context.HttpContext.TraceIdentifier);
        await context.HttpContext.Response.WriteAsJsonAsync(problem, token);
    };

    options.AddPolicy("login", httpContext =>
        RateLimitPartition.GetFixedWindowLimiter(
            partitionKey: httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            factory: _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0
            }));
});

// Health checks (live vs ready separated)
builder.Services.AddHealthChecks()
    .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
    .AddCheck<DatabaseReadinessHealthCheck>("postgres", tags: ["ready"])
    .AddCheck<FileStorageHealthCheck>("file_storage", tags: ["ready"]);

// OpenAPI (exposed in Development only)
builder.Services.AddOpenApi();

// Application Services & Observability
builder.Services.AddSingleton<AppMetrics>();
builder.Services.AddSingleton<IFileStorage, LocalFileStorage>();
builder.Services.AddHostedService<JobWorkerService>();
builder.Services.AddScoped<IAuthorizationScopeService, AuthorizationScopeService>();
builder.Services.AddScoped<IAuditWriter, AuditWriter>();
builder.Services.AddScoped<ExpenseService>();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
});

var app = builder.Build();

// Explicit CLI seed command: `dotnet run -- --seed`
if (args.Contains("--seed", StringComparer.OrdinalIgnoreCase))
{
    await SeedData.RunAsync(app.Services, app.Configuration, app.Logger);
    return;
}

// 12-stage request pipeline (aligned with Task 00.3 & README.md)
app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<RequestMetricsMiddleware>();
app.UseExceptionHandler();

// Normalize empty 404/405/etc. responses on /api/* into ProblemDetails JSON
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

    ctx.Response.ContentType = "application/problem+json; charset=utf-8";
    var problem = GlobalExceptionHandler.CreateProblem(status, code, title, ctx.TraceIdentifier);
    await ctx.Response.WriteAsJsonAsync(problem);
});

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.UseMiddleware<CsrfValidationMiddleware>();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi("/openapi/v1.json");
}

app.MapHealthChecks("/health/live", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("live")
});

app.MapHealthChecks("/health/ready", new HealthCheckOptions
{
    Predicate = check => check.Tags.Contains("ready")
});

app.MapControllers();

app.Run();

public partial class Program;

file sealed class DatabaseReadinessHealthCheck : IHealthCheck
{
    private readonly AppDbContext _dbContext;

    public DatabaseReadinessHealthCheck(AppDbContext dbContext)
    {
        _dbContext = dbContext;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var canConnect = await _dbContext.Database.CanConnectAsync(cancellationToken);
            return canConnect
                ? HealthCheckResult.Healthy("PostgreSQL connection is healthy.")
                : HealthCheckResult.Unhealthy("Cannot connect to PostgreSQL.");
        }
        catch (Exception ex)
        {
            return HealthCheckResult.Unhealthy("PostgreSQL readiness check failed.", ex);
        }
    }
}

file sealed class FileStorageHealthCheck : IHealthCheck
{
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _env;

    public FileStorageHealthCheck(IConfiguration configuration, IHostEnvironment env)
    {
        _configuration = configuration;
        _env = env;
    }

    public Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var configured = _configuration["Storage:LocalPath"];
            var rootPath = string.IsNullOrWhiteSpace(configured)
                ? Path.Combine(_env.ContentRootPath, "App_Data", "private-files")
                : configured;
            Directory.CreateDirectory(rootPath);
            var probeFile = Path.Combine(rootPath, $".probe-{Guid.NewGuid():N}");
            File.WriteAllText(probeFile, "ok");
            File.Delete(probeFile);
            return Task.FromResult(HealthCheckResult.Healthy("Private file storage is writable."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(HealthCheckResult.Unhealthy("Private file storage check failed.", ex));
        }
    }
}
