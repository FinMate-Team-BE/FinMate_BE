using FinMate.Application.Common.Interfaces;
using FinMate.Application.Community;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Community;

public class SpentHereVerifierReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function379", typeof(SpentHereVerifierReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task IsVerified_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var state = d.InputString("transaction");
        var tx = state == "missing" ? null : new Transaction
        {
            Id = EntityId, UserId = UserId, MerchantName = d.InputString("merchantName") == "null" ? null : d.InputString("merchantName"),
            TransactionType = Enum.Parse<TransactionType>(d.InputString("type")),
            Status = Enum.Parse<TransactionStatus>(d.InputString("status")),
            IsReversed = d.InputBool("reversed"),
            Category = d.InputBool("loanCategory") ? new Category { Slug = Category.LoanSlug } : new Category { Slug = "food" },
            TransactedAt = DateTimeOffset.UtcNow.AddDays(-d.Input.GetProperty("daysAgo").GetInt64()).AddMinutes(d.Input.GetProperty("daysAgo").GetInt64() == 30 ? 5 : 0),
        };
        c.M<ITransactionRepository>().Setup(r => r.GetByIdAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(tx);

        var result = await c.Create<SpentHereVerifier>().IsVerifiedAsync(UserId, d.InputBool("hasTransactionId") ? EntityId : null, d.InputString("placeKey"), 30);

        result.Should().Be(d.Expected.GetProperty("verified").GetBoolean());
    }
}
