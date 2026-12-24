using FinMate.Application.Common.Interfaces;
using FinMate.Application.NetWorth.Queries;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.NetWorth;

public class NetWorthReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function456", typeof(NetWorthReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task NetWorth_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        long L(string k) => d.Input.GetProperty(k).GetInt64();
        var wallets = d.InputString("wallets").Split(',', StringSplitOptions.RemoveEmptyEntries)
            .Select((b, i) => new FinancialAccount { Id = Guid.NewGuid(), UserId = UserId, AccountName = $"Ví {i}", AccountType = AccountType.Cash, BalanceCents = long.Parse(b) }).ToList();
        c.M<IFinancialAccountRepository>().Setup(r => r.GetListByUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(wallets);

        var loans = new List<Loan>();
        if (L("lend") > 0) loans.Add(new Loan { Id = Guid.NewGuid(), UserId = UserId, Direction = LoanDirection.Lend, Title = "Cho vay", PrincipalCents = L("lend") + 50, RepaidCents = 50 });
        if (L("borrow") > 0)
        {
            var due = d.InputString("borrowDue");
            loans.Add(new Loan { Id = EntityId, UserId = UserId, Direction = LoanDirection.Borrow, Title = "Vay", PrincipalCents = L("borrow"),
                DueDate = due == "null" ? null : DateOnly.Parse(due), Status = Enum.Parse<LoanStatus>(d.InputString("borrowStatus")) });
        }
        c.M<ILoanRepository>().Setup(r => r.ListOpenAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(loans);

        var itemId = Guid.Parse("99999999-9999-9999-9999-999999999999");
        var items = L("installmentTotal") == 0 ? new List<RecurringItem>() :
        [
            new RecurringItem
            {
                Id = itemId, UserId = UserId, Name = "Trả góp", AmountCents = 100, Cadence = RecurringCadence.Monthly, AnchorDay = 15,
                NextDueDate = new DateOnly(2027, 1, 15), Status = RecurringStatus.Active, TotalOccurrences = (int)L("installmentTotal"),
                LivePaymentCount = (int)L("installmentPaid"),
                Direction = d.InputString("installmentDirection") == "inflow" ? RecurringDirection.Inflow : RecurringDirection.Outflow,
            },
        ];
        c.M<IRecurringItemRepository>().Setup(r => r.ListAsync(UserId, null, It.IsAny<CancellationToken>())).ReturnsAsync(items);

        var r = await c.Create<GetNetWorthQueryHandler>().HandleAsync(new GetNetWorthQuery(UserId));

        r.TotalAssetsCents.Should().Be(d.Expected.GetProperty("assets").GetInt64());
        r.LoanDebtCents.Should().Be(d.Expected.GetProperty("loanDebt").GetInt64());
        r.InstallmentDebtCents.Should().Be(d.Expected.GetProperty("installmentDebt").GetInt64());
        r.NetWorthCents.Should().Be(d.Expected.GetProperty("netWorth").GetInt64());
        string.Join("|", r.Warnings).Should().Be(d.ExpectedString("warnings"));
        var dup = r.LoanDebts.SingleOrDefault()?.DuplicateOfRecurringItemId;
        (dup is null ? "null" : "installment").Should().Be(d.ExpectedString("duplicateOf"));
    }
}
