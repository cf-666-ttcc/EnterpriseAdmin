using EnterpriseAdmin.Api.Common.Errors;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;

namespace EnterpriseAdmin.UnitTests;

public sealed class ProblemDetailsMappingTests
{
    [Fact]
    public void MapException_ApiException_PreservesStatusCodeAndTraceId()
    {
        var ex = ApiException.Conflict("EXPENSE_VERSION_CONFLICT", "申请状态已变更");
        var problem = GlobalExceptionHandler.MapException(ex, "trace-123");

        Assert.Equal(409, problem.Status);
        Assert.Equal("about:blank", problem.Type);
        Assert.Equal("申请状态已变更", problem.Title);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", problem.Extensions["code"]);
        Assert.Equal("trace-123", problem.Extensions["traceId"]);
    }

    [Fact]
    public void MapException_DbUpdateConcurrencyException_MapsTo409ExpenseVersionConflict()
    {
        var problem = GlobalExceptionHandler.MapException(new DbUpdateConcurrencyException("concurrency"), "trace-456");

        Assert.Equal(409, problem.Status);
        Assert.Equal("EXPENSE_VERSION_CONFLICT", problem.Extensions["code"]);
        Assert.Equal("trace-456", problem.Extensions["traceId"]);
    }

    [Fact]
    public void MapException_UnexpectedException_MapsTo500WithoutLeakingDetails()
    {
        var problem = GlobalExceptionHandler.MapException(
            new InvalidOperationException("SELECT * FROM users WHERE secret='123'"),
            "trace-789");

        Assert.Equal(500, problem.Status);
        Assert.Equal("INTERNAL_SERVER_ERROR", problem.Extensions["code"]);
        Assert.Equal("trace-789", problem.Extensions["traceId"]);
        Assert.Null(problem.Detail);
        Assert.DoesNotContain("secret", problem.Title ?? string.Empty);
    }
}
