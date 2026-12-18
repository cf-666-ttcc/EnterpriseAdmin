using System.Text;
using EnterpriseAdmin.Api.Common.Errors;
using EnterpriseAdmin.Api.Modules.Jobs.Services;
using EnterpriseAdmin.Api.Modules.Organization.Contracts;
using EnterpriseAdmin.Api.Modules.Organization.Dtos;
using EnterpriseAdmin.Api.Modules.Permissions;
using EnterpriseAdmin.Api.Modules.Permissions.Services;
using EnterpriseAdmin.Api.Modules.Transfers.Services;

namespace EnterpriseAdmin.UnitTests;

public sealed class PositionCsvUnitTests
{
    private static readonly Guid DeptA = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly EffectiveDataScope AllScope = new(true, true, false, new HashSet<Guid>());

    private sealed class StubPositionOperations(
        Dictionary<string, Guid>? departments = null,
        HashSet<string>? usedCodes = null) : IPositionOperations
    {
        private readonly Dictionary<string, Guid> _departments = departments ?? new(StringComparer.Ordinal) { ["DEPT-A"] = DeptA };
        private readonly HashSet<string> _usedCodes = usedCodes ?? [];

        public Task<(Dictionary<string, Guid> Departments, HashSet<string> UsedCodes)> ResolveCodesAsync(
            string[] departments, string[] codes, EffectiveDataScope scope, CancellationToken ct) =>
            Task.FromResult((_departments, _usedCodes));

        public IQueryable<PositionExportRow> QueryForExport(
            UserAuthContext actor, EffectiveDataScope scope, Guid? departmentId, bool? isActive,
            string? keyword, string? sortBy, string? sortDir, string? category = null,
            DateTime? createdFromUtc = null, DateTime? createdToUtc = null) =>
            Array.Empty<PositionExportRow>().AsQueryable();

        public Guid StageCreation(Guid owner, string actorName, string trace, CreatePositionRequest request) => Guid.NewGuid();
    }

    [Fact]
    public async Task ValidateAsync_ParsesQuotedCommasAndMultilineRows_WithAccurateStartLineNumbers()
    {
        var csv = PositionCsv.Header
            + "\r\n001,\"岗位,一\",DEPT-A,10"
            + "\r\n002,\"九\n号\",DEPT-A,20"
            + "\r\n003,三,UNKNOWN,30";
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));

        var (rows, errors) = await PositionCsv.ValidateAsync(new StubPositionOperations(), stream, AllScope, CancellationToken.None);

        Assert.Equal(3, rows.Count);
        Assert.Equal(2, rows[0].Line);
        Assert.Equal("岗位,一", rows[0].Request.Name);
        Assert.Equal(3, rows[1].Line);
        Assert.Equal("九\n号", rows[1].Request.Name);
        Assert.Equal(5, rows[2].Line);
        var deptErr = Assert.Single(errors);
        Assert.Equal(5, deptErr.Line);
        Assert.Equal("DEPARTMENT", deptErr.Code);
    }

    [Fact]
    public async Task ValidateAsync_ReportsQuotesColumnsAndFormulaErrors_AndContinuesReading()
    {
        var csv = PositionCsv.Header
            + "\r\n001,bad\"quote,DEPT-A,1"
            + "\r\n002,only-two-cols"
            + "\r\n003,=SUM(A1:A2),DEPT-A,3";
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));

        var (rows, errors) = await PositionCsv.ValidateAsync(new StubPositionOperations(), stream, AllScope, CancellationToken.None);

        Assert.Single(rows);
        Assert.Contains(errors, e => e.Line == 2 && e.Code == "QUOTES");
        Assert.Contains(errors, e => e.Line == 3 && e.Code == "COLUMNS");
        Assert.Contains(errors, e => e.Line == 4 && e.Code == "TEXT");
    }

    [Fact]
    public async Task ValidateAsync_RejectsInvalidHeaderAndInvalidUtf8()
    {
        await using var badHeader = new MemoryStream(Encoding.UTF8.GetBytes("wrong,header\r\n1,2"));
        var headerEx = await Assert.ThrowsAsync<ApiException>(() =>
            PositionCsv.ValidateAsync(new StubPositionOperations(), badHeader, AllScope, CancellationToken.None));
        Assert.Equal("CSV_HEADER", headerEx.Code);

        await using var badUtf8 = new MemoryStream([0xFF, 0xFE, 0x80]);
        var encEx = await Assert.ThrowsAsync<ApiException>(() =>
            PositionCsv.ValidateAsync(new StubPositionOperations(), badUtf8, AllScope, CancellationToken.None));
        Assert.Equal("CSV_ENCODING", encEx.Code);
    }

    [Fact]
    public async Task ValidateAsync_SkipsWhitespaceOnlyLinesWithoutFalseColumnErrors()
    {
        var csv = PositionCsv.Header
            + "\r\n\n\n001,\"甲\n乙\",DEPT-A,\n  \n002,,DEPT-A,\n";
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(csv));

        var (rows, errors) = await PositionCsv.ValidateAsync(new StubPositionOperations(), stream, AllScope, CancellationToken.None);

        Assert.Equal(2, rows.Count);
        var nameErr = Assert.Single(errors);
        Assert.Equal(7L, nameErr.Line);
        Assert.Equal("NAME", nameErr.Code);
    }

    [Fact]
    public void CsvSecurityHelper_BuildRow_FormatsRfc4180WithoutTrailingNewline()
    {
        var row = CsvSecurityHelper.BuildRow("001", "hello, \"world\"", " =CMD", "10");
        Assert.Equal("001,\"hello, \"\"world\"\"\",' =CMD,10", row);
    }
}
