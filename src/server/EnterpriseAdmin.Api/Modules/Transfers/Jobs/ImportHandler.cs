using System.Globalization;
using System.Text.Json;
using EnterpriseAdmin.Api.Modules.Jobs.Entities;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Transfers.Services;

namespace EnterpriseAdmin.Api.Modules.Transfers.Jobs;

internal sealed class ImportHandler(PositionTransfers transfers, PositionImportService imports) : TransferHandler(transfers)
{
    protected override async Task<JobFile> ExecuteCsvAsync(BackgroundJob job, CancellationToken ct)
    {
        var id = JsonSerializer.Deserialize<Guid>(job.PayloadJson!);
        var written = await imports.CommitAsync(job, id, ct);
        return Csv($"positions-created-{written.Length}.csv", written.Select(r => CsvSecurityHelper.BuildRow(
            r.Line.ToString(CultureInfo.InvariantCulture), r.PositionId.ToString())).Prepend("line,positionId"));
    }
}
