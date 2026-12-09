using FinMate.Application.Common;
using FinMate.Application.Loans;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Loans;

public class LoanSuggestionRankerReportTests(ITestOutputHelper output)
{
    private static readonly DateOnly Today = VietnamTime.DateOf(Now);

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function346", typeof(LoanSuggestionRankerReportTests).FullName!);

    private static Loan NewLoan(string who, LoanDirection direction, long remaining, int dueInDays, decimal rate = 0)
        => new()
        {
            Id = Guid.NewGuid(), UserId = UserId, Direction = direction, Title = $"Khoản {who}", Counterparty = who, PrincipalCents = remaining, RepaidCents = 0,
            Status = LoanStatus.Open, DueDate = Today.AddDays(dueInDays), StartDate = Today, InterestRatePercentYear = rate,
        };

    [Theory, MemberData(nameof(Cases))]
    public void Rank_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var loans = new[]
        {
            NewLoan("Nam", LoanDirection.Borrow, 300_000, 10, d.Input.GetProperty("namRatePercentYear").GetInt32()),
            NewLoan("Lan", LoanDirection.Borrow, 500_000, 5),
            NewLoan("Hùng", LoanDirection.Lend, 200_000, 3),
        };
        var hint = d.InputString("hint");
        var input = new LoanSuggestionInput(Enum.Parse<TransactionType>(d.InputString("type")), d.Input.GetProperty("amountCents").GetInt64(),
            d.InputString("text"), hint == "none" ? null : Enum.Parse<DebtHintStrength>(hint));
        var rules = new LoanSuggestionRules(Today, 10_000, ["anh", "chị"], d.Input.GetProperty("max").GetInt32());

        var result = LoanSuggestionRanker.Rank(input, loans, rules);

        string.Join(',', result.Select(r => r.Counterparty)).Should().Be(d.ExpectedString("order") == "none" ? "" : d.ExpectedString("order"));
        (result.FirstOrDefault()?.InterestCents ?? 0).Should().Be(d.Expected.GetProperty("firstInterestCents").GetInt64());
    }
}
