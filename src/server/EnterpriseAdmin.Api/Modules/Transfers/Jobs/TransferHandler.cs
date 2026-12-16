using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Transfers.Services;

namespace EnterpriseAdmin.Api.Modules.Transfers.Jobs;

internal abstract class TransferHandler(PositionTransfers transfers) : IJobHandler, IJobResultAccess
{
    protected PositionTransfers Transfers { get; } = transfers;

    public Task<IReadOnlyDictionary<Guid, JobResultDecision>> EvaluateDownloadsAsync(
        Guid ownerId, string jobType, IReadOnlyList<JobResultRequest> results, CancellationToken ct) =>
        Transfers.EvaluateDownloadsAsync(ownerId, jobType, results, ct);

    public async Task AuthorizeRetryAsync(BackgroundJob job, CancellationToken ct) =>
        await ((IJobResultAccess)this).AuthorizeDownloadAsync(job, ct);

    public async Task<JobFile?> ExecuteAsync(BackgroundJob job, CancellationToken ct)
    {
        try
        {
            return await ExecuteCsvAsync(job, ct);
        }
        catch (ApiException ex)
        {
            throw new PermanentJobException(ex.Message);
        }
    }

    protected abstract Task<JobFile> ExecuteCsvAsync(BackgroundJob job, CancellationToken ct);

    protected static JobFile Csv(string name, IEnumerable<string> lines) =>
        new(Guid.CreateVersion7(), name, "text/csv; charset=utf-8", new MemoryStream(CsvSecurityHelper.BuildUtf8Csv(lines)));
}
