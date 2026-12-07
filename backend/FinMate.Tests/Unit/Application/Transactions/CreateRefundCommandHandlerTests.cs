using FinMate.Application.Common.Exceptions;
using FinMate.Application.Transactions.Commands;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class CreateRefundCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function23", typeof(CreateRefundCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        TransactionHandlerReportContext c = new();
        c.B.TransactionType = TransactionType.Credit; c.B.Status = TransactionStatus.Confirmed; c.B.Relation = TransactionRelation.Refund; c.B.RelatedTransactionId = c.A.Id;
        c.A.GroupFundEntryId = data.InputBool("groupLinked") ? Guid.NewGuid() : null;
        long refunded = data.Input.GetProperty("alreadyRefundedCents").GetInt64();
        c.Transactions.Setup(t => t.SumConfirmedRefundsAsync(c.UserId, c.A.Id, null, It.IsAny<CancellationToken>())).ReturnsAsync(refunded);
        c.Ledger.Setup(l => l.AttachAsync(c.UserId, c.A, It.IsAny<Transaction>(), It.IsAny<TransactionRelation>(), null, It.IsAny<CancellationToken>()))
            .Callback<Guid, Transaction, Transaction, TransactionRelation, RefundScopeSnapshot?, CancellationToken>((_, original, refund, relation, _, _) => { refund.Relation = relation; refund.RelatedTransactionId = original.Id; })
            .ReturnsAsync(RefundEffects.None);
        Guid? replayId = data.InputBool("replay") ? Guid.NewGuid() : null;
        if (replayId is { } key) c.Transactions.Setup(t => t.GetByClientRequestIdAsync(c.UserId, key, It.IsAny<CancellationToken>())).ReturnsAsync(c.B);
        if (!data.InputBool("accountExists")) c.Accounts.Setup(a => a.GetByIdAsync(c.From.Id, c.UserId, It.IsAny<CancellationToken>())).ReturnsAsync((FinancialAccount?)null);
        Transaction? saved = null;
        c.Transactions.Setup(t => t.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>())).Callback<Transaction, CancellationToken>((t, _) => saved = t);
        CreateRefundCommand command = new(c.UserId, c.A.Id, data.InputNullableLong("amountCents"), Relation: data.InputNullableString("relation") is { } relation ? Enum.Parse<TransactionRelation>(relation) : null, ClientRequestId: replayId);
        CreateRefundCommandHandler handler = new(c.Transactions.Object, c.Accounts.Object, c.Ledger.Object, c.Alerts.Object, c.Cache.Object, new CreateRefundCommandValidator());
        if (data.ExpectedString("outcome") != "Success")
        {
            await TransactionHandlerReportContext.AssertErrorAsync(() => handler.HandleAsync(command), data); c.AssertNoWrite(); return;
        }
        var result = await handler.HandleAsync(command);
        if (data.InputBool("replay")) { result.AlreadyExisted.Should().BeTrue(); result.Transaction.Id.Should().Be(c.B.Id); c.AssertNoWrite(); return; }
        result.AlreadyExisted.Should().BeFalse(); saved.Should().NotBeNull();
        saved!.AmountCents.Should().Be(data.Expected.GetProperty("amountCents").GetInt64());
        saved.RelatedTransactionId.Should().Be(c.A.Id); saved.TransactionType.Should().Be(TransactionType.Credit); saved.Status.Should().Be(TransactionStatus.Confirmed);
        c.From.BalanceCents.Should().Be(1_000_000 + saved.AmountCents); saved.BalanceAfterCents.Should().Be(c.From.BalanceCents);
        c.Transactions.Verify(t => t.AddAsync(saved, It.IsAny<CancellationToken>()), Times.Once);
    }
}
