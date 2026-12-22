using Asp.Versioning;
using EnterpriseAdmin.Api.Common.Security;
using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security.Claims;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using EnterpriseAdmin.Agents.Configuration;
using EnterpriseAdmin.Api.Common.Caching;
using EnterpriseAdmin.Api.Common.Persistence;
using EnterpriseAdmin.Api.Common.Configuration;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Common.IntegrationEvents;
using EnterpriseAdmin.Api.Common.Observability;
using EnterpriseAdmin.Api.Common.OpenApi;
using EnterpriseAdmin.Api.Common.Realtime;
using EnterpriseAdmin.Api.Common.Validation;
using EnterpriseAdmin.Api.Data;
using EnterpriseAdmin.Api.Modules.Jobs.Configuration;
using Hangfire;
using Hangfire.PostgreSql;
using FluentValidation;
using System.Text.Json.Nodes;
using EnterpriseAdmin.Api.Modules;
using EnterpriseAdmin.Api.Modules.Auth.Services;
using EnterpriseAdmin.Api.Modules.Auth.Persistence;
using EnterpriseAdmin.Api.Modules.ModuleManagement.Filters;
using EnterpriseAdmin.Api.Modules.Organization.Entities;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Entities;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.System.Services;
using EnterpriseAdmin.Api.Modules.Auth.Application;
using Microsoft.Extensions.Caching.Hybrid;
using Microsoft.OpenApi;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.Timeouts;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.ResponseCompression;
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
        services.AddSingleton(TimeProvider.System);
        AddApplicationOptions(services);

        var connectionString = configuration.GetConnectionString("DefaultConnection")
            ?? (environment.IsDevelopment()
                ? "Host=localhost;Port=5432;Database=enterprise_admin_dev;Username=ea_dev_user;Password=CHANGE_ME_LOCAL_DEV_ONLY"
                : null);

        ConfigureDataProtection(services, configuration, environment, connectionString);
        AddCachingAndPersistence(services, configuration, connectionString);

        AddIdentityAndAuth(services, configuration, environment);
        AddControllersAndValidation(services);
        AddRateLimitingPolicies(services, configuration);
        AddForwardedHeadersConfig(services, configuration);
        AddRequestTimeoutsPolicy(services, configuration);
        services.AddEnterpriseAdminEventBus(configuration, connectionString);
        AddEnterpriseAdminHangfire(services, configuration, connectionString);
        services.AddEnterpriseAdminObservability(configuration);

        AddApiContractAndHealthChecks(services);

        return services;
    }

    private static void AddApplicationOptions(IServiceCollection services)
    {
        services.AddOptions<AuthOptions>()
            .BindConfiguration(AuthOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<LimitsOptions>()
            .BindConfiguration(LimitsOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<Microsoft.AspNetCore.Http.Features.FormOptions>()
            .Configure<Microsoft.Extensions.Options.IOptions<LimitsOptions>>((formOptions, limits) =>
            {
                formOptions.MultipartBodyLengthLimit = limits.Value.EffectiveUploadRequestBodyLimitBytes;
            });
        services.AddOptions<RateLimitingOptions>()
            .BindConfiguration(RateLimitingOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<StorageOptions>()
            .BindConfiguration(StorageOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<ObservabilityOptions>()
            .BindConfiguration(ObservabilityOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<TimeoutsOptions>()
            .BindConfiguration(TimeoutsOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<CacheOptions>()
            .BindConfiguration(CacheOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<AgentProviderOptions>()
            .BindConfiguration(AgentProviderOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();
    }

    private static void ConfigureDataProtection(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment,
        string? connectionString)
    {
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
    }

    private static void AddCachingAndPersistence(
        IServiceCollection services,
        IConfiguration configuration,
        string? connectionString)
    {
        var cacheOptions = configuration.GetSection(CacheOptions.SectionName).Get<CacheOptions>() ?? new CacheOptions();
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cacheOptions.MemorySizeLimitMb);
        var defaultExpiration = TimeSpan.FromMinutes(Math.Clamp(cacheOptions.DefaultExpirationMinutes, 1, 1440));
        services.AddMemoryCache(options =>
        {
            options.SizeLimit = cacheOptions.MemorySizeLimitMb * 1024L * 1024;
            options.TrackStatistics = true;
        });
        services.AddHybridCache(options => options.DefaultEntryOptions = new HybridCacheEntryOptions
        {
            LocalCacheExpiration = defaultExpiration,
            Flags = HybridCacheEntryFlags.DisableDistributedCache
        });
        services.AddSingleton<ICacheTelemetryTracker, CacheTelemetryTracker>();
        services.AddSingleton<IAppCache, HybridAppCache>();
        services.AddSingleton<AuthCache>();
        services.AddSingleton<IAuthCacheInvalidator>(sp => sp.GetRequiredService<AuthCache>());
        services.AddSingleton<IAuthCacheDiagnostics>(sp => sp.GetRequiredService<AuthCache>());
        services.AddSingleton<ICacheBackendDiagnostics, InMemoryCacheBackendDiagnostics>();
        services.AddSingleton<ICacheRegionRegistry, CacheRegionRegistry>();
        services.AddHttpContextAccessor();
        services.AddSingleton<AuthCommitInterceptor>();
        services.AddSingleton<AuditingAndConcurrencyInterceptor>();
        services.AddEnterpriseAdminRealtime();
        services.AddSingleton<NotificationCommitInterceptor>();
        services.AddDbContextPool<AppDbContext>((sp, options) =>
            options.UseNpgsql(connectionString, npgsql => npgsql.CommandTimeout(30))
                .AddInterceptors(
                    sp.GetRequiredService<AuthCommitInterceptor>(),
                    sp.GetRequiredService<AuditingAndConcurrencyInterceptor>(),
                    sp.GetRequiredService<EnterpriseAdmin.Api.Modules.Logging.Collectors.EntityChangeLogInterceptor>(),
                    sp.GetRequiredService<NotificationCommitInterceptor>()));
        services.AddScoped<IAppUnitOfWork, EfAppUnitOfWork>();
        services.AddScoped<IAudienceDirectory, EfAudienceDirectory>();
    }

    private static void AddApiContractAndHealthChecks(IServiceCollection services)
    {
        services.AddProblemDetails();
        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = false;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
            options.MimeTypes = ResponseCompressionDefaults.MimeTypes.Concat([
                "application/json",
                "application/problem+json",
                "image/svg+xml"
            ]);
        });
        services.AddExceptionHandler<GlobalExceptionHandler>();
        // Describe JSON numbers as written, without changing MVC's input parsing.
        services.ConfigureHttpJsonOptions(options => options.SerializerOptions.NumberHandling = JsonNumberHandling.Strict);
        services.AddApiVersioning(options =>
        {
            options.ApiVersionReader = new UrlSegmentApiVersionReader();
            options.ReportApiVersions = true;
        }).AddMvc().AddApiExplorer(options =>
        {
            options.GroupNameFormat = "'v'VVV";
            options.SubstituteApiVersionInUrl = true;
        });
        services.AddOpenApi("v1", options =>
        {
            options.AddOperationTransformer((operation, context, _) =>
            {
                if (operation.Parameters is { Count: > 0 })
                {
                    foreach (var parameter in operation.Parameters)
                    {
                        if (parameter is OpenApiParameter { In: ParameterLocation.Query, Name.Length: > 0 } qp)
                        {
                            qp.Name = JsonNamingPolicy.CamelCase.ConvertName(qp.Name);
                        }
                    }
                }

                if (operation.Responses != null)
                {
                    foreach (var (code, response) in operation.Responses)
                    {
                        if (code is not ("201" or "202") || response is not OpenApiResponse success) continue;
                        success.Headers ??= new Dictionary<string, IOpenApiHeader>();
                        success.Headers["Location"] = new OpenApiHeader
                        {
                            Required = true,
                            Description = code == "201" ? "新资源地址" : "任务状态地址，与 statusUrl 一致",
                            Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri-reference" }
                        };
                    }
                }
                var requirement = context.Description.ActionDescriptor.EndpointMetadata.OfType<RequirePermissionAttribute>().SingleOrDefault();
                if (requirement is not null)
                {
                    operation.Description = $"所需权限（任一） {string.Join(", ", requirement.Codes)}。数据范围按具体操作校验。";
                }
                return Task.CompletedTask;
            });

            options.AddSchemaTransformer((schema, context, _) =>
            {
                var attr = context.JsonPropertyInfo?.AttributeProvider?
                    .GetCustomAttributes(typeof(OpenApiStringEnumAttribute), inherit: false)
                    .OfType<OpenApiStringEnumAttribute>()
                    .FirstOrDefault();
                if (attr is { Values.Count: > 0 })
                {
                    var nodes = new List<JsonNode>(attr.Values.Count + 1);
                    foreach (var value in attr.Values)
                    {
                        nodes.Add(JsonValue.Create(value)!);
                    }
                    if (schema.Type?.HasFlag(JsonSchemaType.Null) == true)
                    {
                        nodes.Add(null!);
                    }
                    schema.Enum = nodes;
                }
                return Task.CompletedTask;
            });
        });

        services.AddSingleton<FileStorageHealthCheck>();
        services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), tags: ["live"])
            .AddCheck<DatabaseReadinessHealthCheck>("postgres", tags: ["ready"])
            .AddCheck<FileStorageHealthCheck>("file_storage", tags: ["ready"]);
    }

    public static IServiceCollection AddEnterpriseAdminModules(this IServiceCollection services)
    {
        services.AddSingleton<AppMetrics>();
        services.AddSingleton<RuntimeHttpMetricsStore>();
        var errors = ModuleManifestValidator.Validate(ModuleCatalog.All, PermissionCatalog.AllCodes);
        if (errors.Count > 0)
        {
            throw new InvalidOperationException(string.Join(Environment.NewLine, errors.Select(e => e.Message)));
        }

        foreach (var module in ModuleCatalog.All)
        {
            ModuleRegistrationCatalog.RegisterServices(module.Key, services);
        }

        EnterpriseAdmin.Api.Modules.Logging.LoggingHostExtensions.DecorateAuthorizationScopeWithLogging(services);

        return services;
    }

    private static void AddEnterpriseAdminHangfire(
        IServiceCollection services,
        IConfiguration configuration,
        string? connectionString)
    {
        services.AddOptions<HangfireOptions>()
            .BindConfiguration(HangfireOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        var options = configuration.GetSection(HangfireOptions.SectionName).Get<HangfireOptions>() ?? new HangfireOptions();
        var useInMemory = string.Equals(options.Storage, "InMemory", StringComparison.OrdinalIgnoreCase);

        services.AddHangfire(config =>
        {
            config.SetDataCompatibilityLevel(CompatibilityLevel.Version_180)
                .UseSimpleAssemblyNameTypeSerializer()
                .UseRecommendedSerializerSettings();

            if (useInMemory)
            {
                config.UseInMemoryStorage();
            }
            else
            {
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required when Hangfire:Storage is 'PostgreSql'.");
                }

                config.UsePostgreSqlStorage(
                    pg => pg.UseNpgsqlConnection(connectionString),
                    new PostgreSqlStorageOptions
                    {
                        SchemaName = options.SchemaName
                    });
            }
        });

        if (options.EnableServer)
        {
            services.AddHangfireServer(server =>
            {
                server.WorkerCount = options.WorkerCount;
                server.Queues = options.Queues is { Length: > 0 } ? options.Queues : ["default", "heavy"];
            });
        }
    }

    private static void AddIdentityAndAuth(
        IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddScoped<AuthService>();
        services.AddScoped<IDataRetentionStore, EfSessionDataRetentionStore>();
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
                // Dynamic password policy is enforced at runtime by DynamicPasswordValidator via ISecurityPolicyProvider.
                options.Password.RequireDigit = false;
                options.Password.RequireLowercase = false;
                options.Password.RequireUppercase = false;
                options.Password.RequireNonAlphanumeric = false;
                options.Password.RequiredLength = 1;

                options.Lockout.AllowedForNewUsers = true;
                options.Lockout.MaxFailedAccessAttempts = maxFailedAttempts;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(lockoutMinutes);

                options.User.RequireUniqueEmail = true;
            })
            .AddPasswordValidator<DynamicPasswordValidator>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        services.AddAuthentication().AddEnterpriseSignOn(configuration);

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

                var policyProvider = ctx.HttpContext.RequestServices.GetService<ISecurityPolicyProvider>();
                var effectiveIdleMinutes = idleTimeoutMinutes;
                var effectiveAbsoluteHours = absoluteTimeoutHours;
                if (policyProvider is not null)
                {
                    var policy = await policyProvider.GetSnapshotAsync(ctx.HttpContext.RequestAborted);
                    effectiveIdleMinutes = policy.SessionIdleTimeoutMinutes;
                    effectiveAbsoluteHours = policy.SessionAbsoluteTimeoutHours;
                }

                // Enforce absolute session timeout regardless of sliding expiration activity
                var nowUtc = ctx.HttpContext.RequestServices.GetService<TimeProvider>()?.GetUtcNow() ?? DateTimeOffset.UtcNow;
                if (ctx.Properties.IssuedUtc.HasValue
                    && nowUtc - ctx.Properties.IssuedUtc.Value > TimeSpan.FromHours(effectiveAbsoluteHours))
                {
                    ctx.RejectPrincipal();
                    await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                    return;
                }

                // Validate persistent UserSession (sid claim) with 60s throttled activity touch
                var sessionService = ctx.HttpContext.RequestServices.GetService<UserSessionService>();
                if (sessionService is not null)
                {
                    if (!ctx.Principal.TryGetSessionId(out var sessionId)
                        || !ctx.Principal.TryGetUserId(out var userId)
                        || !await sessionService.ValidateAndTouchAsync(
                            sessionId,
                            userId,
                            ClientNetworkHelper.GetClientIp(ctx.HttpContext),
                            TimeSpan.FromMinutes(effectiveIdleMinutes),
                            ctx.HttpContext.RequestAborted))
                    {
                        ctx.RejectPrincipal();
                        await ctx.HttpContext.SignOutAsync(IdentityConstants.ApplicationScheme);
                    }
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
        services.AddScoped<ISecurityStampValidator, CachedSecurityStampValidator>();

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
        services.AddValidatorsFromAssemblyContaining<Program>(includeInternalTypes: true);
        services
            .AddControllers(options =>
            {
                options.Filters.AddService<ModuleStateFilter>();
                options.Filters.Add<FluentValidationActionFilter>();
                EnterpriseAdmin.Api.Modules.Logging.LoggingHostExtensions.AddLoggingMvcFilters(options);
            })
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
            })
            .ConfigureApiBehaviorOptions(options =>
            {
                options.InvalidModelStateResponseFactory = context =>
                {
                    // FormValueProviderFactory catches Kestrel 413 / MultipartBodyLengthLimit exceptions into ModelState;
                    // surface them as 413 FILE_TOO_LARGE instead of 400 VALIDATION_ERROR.
                    if (IsPayloadTooLargeModelState(context.ModelState))
                    {
                        var limits = context.HttpContext.RequestServices
                            .GetService<Microsoft.Extensions.Options.IOptions<LimitsOptions>>()?.Value;
                        var maxBytes = limits?.MaxUploadFileBytes ?? EnterpriseAdmin.Api.Modules.Jobs.Services.LocalFileStorage.MaxUploadBytes;
                        var limitText = EnterpriseAdmin.Api.Modules.Jobs.Services.LocalFileStorage.FormatLimitText(maxBytes);
                        var tooLargeProblem = GlobalExceptionHandler.CreateProblem(
                            StatusCodes.Status413PayloadTooLarge,
                            "FILE_TOO_LARGE",
                            $"上传文件超过 {limitText} 上限",
                            context.HttpContext.TraceIdentifier);
                        return new ObjectResult(tooLargeProblem)
                        {
                            StatusCode = StatusCodes.Status413PayloadTooLarge,
                            ContentTypes = { "application/problem+json" }
                        };
                    }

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

    private static bool IsPayloadTooLargeModelState(Microsoft.AspNetCore.Mvc.ModelBinding.ModelStateDictionary modelState)
    {
        foreach (var entry in modelState.Values)
        {
            foreach (var err in entry.Errors)
            {
                for (var ex = err.Exception; ex is not null; ex = ex.InnerException)
                {
                    if (ex is Microsoft.AspNetCore.Http.BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge })
                    {
                        return true;
                    }
                    if (ex is InvalidDataException && ex.Message.Contains("Multipart body length limit", StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }

                if (!string.IsNullOrWhiteSpace(err.ErrorMessage)
                    && (err.ErrorMessage.Contains("Multipart body length limit", StringComparison.OrdinalIgnoreCase)
                        || err.ErrorMessage.Contains("Request body too large", StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
        }

        return false;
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
        var agentOptions = configuration.GetSection(AgentProviderOptions.SectionName).Get<AgentProviderOptions>()
            ?? new AgentProviderOptions();
        var agentPermit = Math.Max(1, agentOptions.RateLimitPermitLimit);
        var agentWindow = TimeSpan.FromSeconds(Math.Max(1, agentOptions.RateLimitWindowSeconds));
        var agentMaxConcurrency = Math.Max(1, agentOptions.MaxConcurrency);

        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = async (context, token) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    context.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(CultureInfo.InvariantCulture);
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

            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
            {
                var policy = context.GetEndpoint()?.Metadata.GetMetadata<EnableRateLimitingAttribute>()?.PolicyName;
                return policy switch
                {
                    "export" or "import" => RateLimitPartition.GetConcurrencyLimiter("heavy", _ => new ConcurrencyLimiterOptions { PermitLimit = rl.HeavyConcurrency }),
                    "agent" => RateLimitPartition.GetConcurrencyLimiter("agent-concurrency", _ => new ConcurrencyLimiterOptions { PermitLimit = agentMaxConcurrency }),
                    _ => RateLimitPartition.GetNoLimiter("regular")
                };
            });

            options.AddPolicy("login", httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"login:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = loginPermit,
                        Window = loginWindow,
                        SegmentsPerWindow = 6,
                        QueueLimit = 0
                    }));

            options.AddPolicy("export", httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"export:{ResolveUserOrIpPartition(httpContext)}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = exportPermit,
                        Window = exportWindow,
                        SegmentsPerWindow = 6,
                        QueueLimit = 0
                    }));

            options.AddPolicy("import", httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"import:{ResolveUserOrIpPartition(httpContext)}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = importPermit,
                        Window = importWindow,
                        SegmentsPerWindow = 6,
                        QueueLimit = 0
                    }));

            options.AddPolicy("api", httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"api:{ResolveUserOrIpPartition(httpContext)}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = apiPermit,
                        Window = apiWindow,
                        SegmentsPerWindow = 6,
                        QueueLimit = 0
                    }));

            options.AddPolicy("agent", httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"agent:{ResolveUserOrIpPartition(httpContext)}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = agentPermit,
                        Window = agentWindow,
                        SegmentsPerWindow = 6,
                        QueueLimit = 0
                    }));

            options.AddPolicy("health", httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"health:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 60,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
                        QueueLimit = 0
                    }));

            options.AddPolicy("setup", httpContext =>
                RateLimitPartition.GetSlidingWindowLimiter(
                    partitionKey: $"setup:{httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown"}",
                    factory: _ => new SlidingWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(1),
                        SegmentsPerWindow = 6,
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

    private static void AddRequestTimeoutsPolicy(IServiceCollection services, IConfiguration configuration)
    {
        var timeouts = configuration.GetSection(TimeoutsOptions.SectionName).Get<TimeoutsOptions>() ?? new TimeoutsOptions();
        var defaultTimeout = TimeSpan.FromSeconds(Math.Clamp(timeouts.DefaultSeconds, 1, 300));

        services.AddRequestTimeouts(options =>
        {
            options.DefaultPolicy = new RequestTimeoutPolicy
            {
                Timeout = defaultTimeout,
                TimeoutStatusCode = StatusCodes.Status504GatewayTimeout
            };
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
