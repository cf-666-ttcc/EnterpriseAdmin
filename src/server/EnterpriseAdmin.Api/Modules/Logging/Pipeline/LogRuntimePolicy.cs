namespace EnterpriseAdmin.Api.Modules.Logging.Pipeline;

/// <summary>
/// Lock-free runtime collection policy snapshot updated from SecurityPolicySnapshot,
/// allowing EF interceptors, HttpClient handlers, and filters to check hot-reloaded switches
/// without performing extra database queries on the hot path.
/// </summary>
public sealed class LogRuntimePolicy
{
    public static LogRuntimePolicy Default { get; } = new();

    public string AccessLogMode { get; init; } = "mutations_and_errors";
    public int SlowRequestThresholdMs { get; init; } = 1000;
    public bool DataChangeLogEnabled { get; init; } = true;
    public string PolicyHitLogMode { get; init; } = "denies_and_mutations";
    public bool ExceptionLogRecord4xx { get; init; }
    public bool OutboundHttpLogEnabled { get; init; } = true;
    public int OutboundHttpBodyMaxLength { get; init; } = 2048;
}

public sealed class LogRuntimePolicyHolder
{
    private volatile LogRuntimePolicy _current = LogRuntimePolicy.Default;

    public LogRuntimePolicy Current => _current;

    public void Update(LogRuntimePolicy policy) => _current = policy;
}
