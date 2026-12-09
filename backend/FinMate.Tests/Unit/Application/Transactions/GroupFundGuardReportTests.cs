using FinMate.Application.Common.Exceptions;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class GroupFundGuardReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function195", typeof(GroupFundGuardReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void EnsureNotLinked_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Transaction? transaction = d.InputBool("transactionExists")
            ? new Transaction { Id = Guid.NewGuid(), GroupFundEntryId = d.InputNullableString("groupFundEntryId") is { } id ? Guid.Parse(id) : null }
            : null;
        Action act = () => GroupFundGuard.EnsureNotLinked(transaction);
        if (d.ExpectedString("outcome") == "Success") act.Should().NotThrow();
        else act.Should().Throw<BusinessRuleException>().Where(e => e.ErrorCode == TransactionErrorCodes.GroupFundLinked);
    }
}
