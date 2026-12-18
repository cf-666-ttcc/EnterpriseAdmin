namespace EnterpriseAdmin.Api.Modules.Jobs.Contracts;

public sealed record RecurringTaskTemplateDescriptor(
    string TemplateKey,
    string DisplayName,
    string Description,
    string DefaultCron,
    string DefaultPayloadJson,
    string OwnerModuleKey,
    bool IsBuiltInDefault = false,
    string? DefaultTaskKey = null,
    string? DefaultTaskName = null);

public sealed record RecurringTaskExecutionContext(
    Guid TaskId,
    string TaskKey,
    Guid? CreatedById,
    string? PayloadJson);

public interface IRecurringTaskHandler
{
    RecurringTaskTemplateDescriptor Descriptor { get; }
    Task ExecuteAsync(RecurringTaskExecutionContext context, CancellationToken ct);
}

public static class RecurringTaskRegistration
{
    public static void AddRecurringTaskHandler<THandler>(this IServiceCollection services)
        where THandler : class, IRecurringTaskHandler
    {
        services.AddScoped<IRecurringTaskHandler, THandler>();
    }
}
