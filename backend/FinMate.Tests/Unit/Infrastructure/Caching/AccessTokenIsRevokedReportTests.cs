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

public class AccessTokenIsRevokedReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function459", typeof(AccessTokenIsRevokedReportTests).FullName!);

    private static long? N(UnitReportCaseData d, string k) => d.Input.GetProperty(k).ValueKind == System.Text.Json.JsonValueKind.Number ? d.Input.GetProperty(k).GetInt64() : null;

    [Theory, MemberData(nameof(Cases))]
    public async Task IsRevoked_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var get = c.M<ICacheService>().Setup(x => x.GetAsync<long?>($"auth:revoked-before-ms:{UserId}", It.IsAny<CancellationToken>()));
        if (d.InputBool("cacheFails")) get.ThrowsAsync(new InvalidOperationException("redis down"));
        else get.ReturnsAsync(N(d, "mark"));

        var revoked = await c.Create<AccessTokenRevocationStore>().IsRevokedAsync(UserId, new AccessTokenIssuedAt(N(d, "issuedMs"), N(d, "issuedSeconds")));

        revoked.Should().Be(d.Expected.GetProperty("revoked").GetBoolean());
    }
}
