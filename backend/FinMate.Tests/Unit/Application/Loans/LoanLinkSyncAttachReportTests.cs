using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Loans;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Loans;

public class LoanLinkSyncAttachReportTests(ITestOutputHelper output)
{
    private static readonly Guid LoanId = Guid.Parse("66666666-6666-6666-6666-666666666666");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function335", typeof(LoanLinkSyncAttachReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    [Theory, MemberData(nameof(Cases))]
    public async Task Attach_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var tx = new Transaction
        {
            Id = Guid.NewGuid(), UserId = UserId, AmountCents = L(d, "amountCents"), TransactedAt = Now,
            TransactionType = Enum.Parse<TransactionType>(d.InputString("transactionType")),
            Status = Enum.Parse<TransactionStatus>(d.InputString("status")),
            GroupId = d.InputBool("sharedToGroup") ? EntityId : null,
        };
        var loan = new Loan
        {
            Id = LoanId, UserId = UserId, Direction = Enum.Parse<LoanDirection>(d.InputString("direction")), Title = "Vay anh Nam", Counterparty = "Nam",
            PrincipalCents = L(d, "principalCents"), RepaidCents = L(d, "repaidCents"), InterestRatePercentYear = L(d, "ratePercentYear"),
            StartDate = VietnamTime.DateOf(Now),
        };
        var loans = c.M<ILoanRepository>();
        loans.Setup(r => r.GetOwnedAsync(LoanId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("loanExists") ? loan : null);
        loans.Setup(r => r.IsTransactionLinkedAsync(UserId, tx.Id, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("alreadyLinked"));
        var loanCategory = new Category { Id = Guid.NewGuid(), Slug = Category.LoanSlug, IsSystem = true };
        c.M<ICategoryRepository>().Setup(r => r.GetSystemBySlugAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string slug, CancellationToken _) => slug == Category.LoanSlug ? loanCategory : new Category { Id = Guid.NewGuid(), Slug = slug, IsSystem = true });
        var account = new FinancialAccount { Id = Guid.NewGuid(), UserId = UserId, BalanceCents = 10_000_000 };

        var act = () => c.Create<LoanLinkSync>().AttachOnConfirmAsync(UserId, tx, account, LoanId, Now);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            loan.Repayments.Should().BeEmpty();
            return;
        }
        var result = await act();
        long E(string k) => d.Expected.GetProperty(k).GetInt64();
        result.Link.Kind.Should().Be(d.ExpectedString("kind"));
        loan.Repayments.Should().ContainSingle().Which.AmountCents.Should().Be(E("entryCents"));
        loan.PrincipalCents.Should().Be(E("principalAfterCents"));
        loan.RepaidCents.Should().Be(E("repaidAfterCents"));
        (result.Interest?.AmountCents ?? 0).Should().Be(E("interestCents"));
        tx.AmountCents.Should().Be(E("entryCents"));
        tx.CategoryId.Should().Be(loanCategory.Id);
    }
}
