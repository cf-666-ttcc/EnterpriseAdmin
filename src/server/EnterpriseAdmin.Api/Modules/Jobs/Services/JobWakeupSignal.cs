using System.Threading.Channels;

namespace EnterpriseAdmin.Api.Modules.Jobs.Services;

public sealed record HeavyJobType(string Name);

public interface IJobWakeupSignal
{
    void Notify(string jobType);
    ValueTask WaitAsync(bool heavy, CancellationToken ct);
}

internal sealed class JobWakeupSignal(IEnumerable<HeavyJobType> heavyTypes) : IJobWakeupSignal
{
    private readonly HashSet<string> _heavyTypes = heavyTypes.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
    private readonly Channel<bool> _fast = Channel.CreateBounded<bool>(16);
    private readonly Channel<bool> _heavy = Channel.CreateBounded<bool>(8);

    public void Notify(string jobType) => (_heavyTypes.Contains(jobType) ? _heavy : _fast).Writer.TryWrite(true);

    public async ValueTask WaitAsync(bool heavy, CancellationToken ct)
    {
        using var poll = CancellationTokenSource.CreateLinkedTokenSource(ct);
        poll.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            await (heavy ? _heavy : _fast).Reader.ReadAsync(poll.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // Poll PostgreSQL for retries, expired leases and coalesced signals.
        }
    }
}
