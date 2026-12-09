using FinMate.Application.Loans;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Loans;

public class LoanTotalsRecomputeReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset EarlierSettle = Now.AddDays(-30);

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function336", typeof(LoanTotalsRecomputeReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    [Theory, MemberData(nameof(Cases))]
    public void Recompute_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var loan = new Loan
        {
            PrincipalCents = L(d, "storedPrincipalCents"), RepaidCents = 999,
            Status = Enum.Parse<LoanStatus>(d.InputString("status")),
            SettledAt = d.InputBool("settledBefore") ? EarlierSettle : null,
        };
        void Row(LoanEntryKind kind, long amount, bool deleted = false)
        {
            if (amount > 0) loan.Repayments.Add(new LoanRepayment { Id = Guid.NewGuid(), Kind = kind, AmountCents = amount, DeletedAt = deleted ? Now : null });
        }
        Row(LoanEntryKind.Principal, L(d, "principalRowsCents"));
        Row(LoanEntryKind.Repayment, L(d, "repaymentRowsCents"));
        Row(LoanEntryKind.Repayment, L(d, "deletedRepaymentCents"), deleted: true);

        LoanTotals.Recompute(loan, Now);

        loan.PrincipalCents.Should().Be(d.Expected.GetProperty("principalCents").GetInt64());
        loan.RepaidCents.Should().Be(d.Expected.GetProperty("repaidCents").GetInt64());
        loan.Status.ToString().Should().Be(d.ExpectedString("status"));
        var settled = d.ExpectedString("settledAt");
        if (settled == "now") loan.SettledAt.Should().Be(Now);
        else if (settled == "kept") loan.SettledAt.Should().Be(EarlierSettle);
        else loan.SettledAt.Should().BeNull();
    }
}
