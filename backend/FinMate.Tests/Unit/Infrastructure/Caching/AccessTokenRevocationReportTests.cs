using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Caching;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Infrastructure.Caching;

public class AccessTokenRevokeAllReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function458", typeof(AccessTokenRevokeAllReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task RevokeAll_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var ttl = d.InputString("ttlMinutes");
        c.M<IConfiguration>().Setup(x => x["JWT_ACCESS_TTL_MINUTES"]).Returns(ttl == "null" ? null : ttl);
        var setup = c.M<ICacheService>().Setup(x => x.SetAsync(It.IsAny<string>(), It.IsAny<long>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()));
        if (d.InputBool("cacheFails")) setup.ThrowsAsync(new InvalidOperationException("redis down"));
        else setup.Returns(Task.CompletedTask);

        var before = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        await c.Create<AccessTokenRevocationStore>().RevokeAllAsync(UserId);
        var after = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        c.M<ICacheService>().Verify(x => x.SetAsync($"auth:revoked-before-ms:{UserId}", It.Is<long>(m => m >= before && m <= after),
            TimeSpan.FromMinutes(d.Expected.GetProperty("ttlMinutes").GetInt64()), It.IsAny<CancellationToken>()), Times.Once);
    }
}
