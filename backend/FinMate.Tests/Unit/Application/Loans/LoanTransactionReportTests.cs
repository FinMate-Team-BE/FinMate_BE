using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Loans;
using FinMate.Application.Transactions.Duplicates;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Loans;

public class LoanTransactionReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> NewCases => UnitReportCaseData.Ids("Function347", typeof(LoanTransactionReportTests).FullName!);
    public static IEnumerable<object[]> SuggestCases => UnitReportCaseData.Ids("Function348", typeof(LoanTransactionReportTests).FullName!);

    [Theory, MemberData(nameof(NewCases))]
    public async Task New_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var duplicates = new Mock<IDuplicateDetector>();
        var link = new LoanTransactionLink(new Mock<IRefundLedger>().Object, d.InputBool("withDuplicateDetector") ? duplicates.Object : null);
        var loan = new Loan { Id = Guid.NewGuid(), Direction = Enum.Parse<LoanDirection>(d.InputString("direction")), Title = "Vay anh Nam", Counterparty = "Nam" };
        var account = new FinancialAccount { Id = Guid.NewGuid(), UserId = UserId, BalanceCents = 5_000_000 };
        var category = new Category { Id = Guid.NewGuid(), Slug = Category.LoanSlug };
        var amount = d.Input.GetProperty("amountCents").GetInt64();

        var t = await link.NewAsync(UserId, loan, Enum.Parse<LoanEntryKind>(d.InputString("kind")), amount, account, category, Now.AddHours(-2), Now, default);

        t.TransactionType.ToString().Should().Be(d.ExpectedString("transactionType"));
        t.Description.Should().Be(d.ExpectedString("description"));
        t.Description.Should().NotContain("Nam");
        account.BalanceCents.Should().Be(d.Expected.GetProperty("balanceCents").GetInt64());
        t.BalanceAfterCents.Should().Be(account.BalanceCents);
        t.Status.Should().Be(TransactionStatus.Confirmed);
        t.CategoryId.Should().Be(category.Id);
        t.AmountCents.Should().Be(amount);
        duplicates.Verify(x => x.MarkSuspectedAsync(t, null, null, It.IsAny<CancellationToken>()), d.InputBool("withDuplicateDetector") ? Times.Once() : Times.Never());
    }

    [Theory, MemberData(nameof(SuggestCases))]
    public async Task SuggestFor_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var loans = d.InputBool("hasOpenLoan")
            ? new List<Loan> { new() { Id = Guid.NewGuid(), UserId = UserId, Direction = LoanDirection.Borrow, Counterparty = "Nam", Title = "Vay", PrincipalCents = 1_000_000, Status = LoanStatus.Open, StartDate = VietnamTime.DateOf(Now) } }
            : new List<Loan>();
        c.M<ILoanRepository>().Setup(r => r.ListOpenAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(loans);
        var t = new Transaction
        {
            Id = Guid.NewGuid(), UserId = UserId, TransactionType = Enum.Parse<TransactionType>(d.InputString("type")), AmountCents = 300_000,
            Status = Enum.Parse<TransactionStatus>(d.InputString("status")), CreatedAt = Now.AddHours(-d.Input.GetProperty("ageHours").GetInt32()),
            MerchantName = d.InputString("merchant") == "null" ? null : d.InputString("merchant"), Description = "CK",
            GroupId = d.InputBool("sharedToGroup") ? EntityId : null,
        };
        var hint = d.InputString("hint");
        var service = new LoanTransactionViewService(c.M<ILoanRepository>().Object, c.M<INotificationLogRepository>().Object, c.M<ISystemConfigProvider>().Object, () => Now);

        var result = await service.SuggestForAsync(UserId, t, hint == "none" ? null : Enum.Parse<DebtHintStrength>(hint));

        result.Should().HaveCount(d.Expected.GetProperty("suggestions").GetInt32());
        c.M<ILoanRepository>().Verify(r => r.ListOpenAsync(UserId, It.IsAny<CancellationToken>()), d.Expected.GetProperty("loansRead").GetBoolean() ? Times.Once() : Times.Never());
    }
}
