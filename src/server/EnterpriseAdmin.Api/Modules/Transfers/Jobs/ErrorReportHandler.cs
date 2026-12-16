using System.Globalization;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Transfers.Services;

namespace EnterpriseAdmin.Api.Modules.Transfers.Jobs;

internal sealed class ErrorReportHandler(PositionTransfers transfers) : TransferHandler(transfers)
{
    protected override async Task<JobFile> ExecuteCsvAsync(BackgroundJob job, CancellationToken ct)
    {
        var id = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
        var preview = await Transfers.GetAsync(job.OwnerId, id, ct);
        return Csv("position-errors.csv", preview.Errors.Select(e => CsvSecurityHelper.BuildRow(
            e.Line.ToString(CultureInfo.InvariantCulture), e.Field, e.Code, e.Suggestion)).Prepend("line,field,code,suggestion"));
    }
}
