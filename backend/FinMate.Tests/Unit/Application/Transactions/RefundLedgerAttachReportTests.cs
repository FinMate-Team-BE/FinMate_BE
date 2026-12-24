using FinMate.Application.Budgets;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class RefundLedgerAttachReportTests(ITestOutputHelper output)
{
    private const string Success = "Success";
    private static readonly DateTimeOffset OriginalAt = new(2026, 10, 10, 5, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset RefundAt = new(2026, 11, 2, 5, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function197", typeof(RefundLedgerAttachReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task AttachAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Category food = new() { Id = Guid.NewGuid(), Slug = "food", Name = "Ăn uống" };
        Transaction original = new()
        {
            Id = Guid.NewGuid(), UserId = userId, AmountCents = 100_000, TransactedAt = OriginalAt, CategoryId = food.Id, Category = food,
            TransactionType = Enum.Parse<TransactionType>(d.InputString("originalType")),
            Status = Enum.Parse<TransactionStatus>(d.InputString("originalStatus")), IsReversed = d.InputBool("originalReversed"),
        };
        Transaction refund = new()
        {
            Id = d.InputBool("refundIsOriginal") ? original.Id : Guid.NewGuid(), UserId = userId, TransactedAt = RefundAt,
            AmountCents = d.Input.GetProperty("refundAmountCents").GetInt64(),
            TransactionType = Enum.Parse<TransactionType>(d.InputString("refundType")),
            Status = Enum.Parse<TransactionStatus>(d.InputString("refundStatus")),
        };
        TransactionRelation relation = Enum.Parse<TransactionRelation>(d.InputString("relation"));
        long already = d.Input.GetProperty("alreadyRefundedCents").GetInt64();
        Mock<ITransactionRepository> transactions = new();
        transactions.Setup(t => t.SumConfirmedRefundsAsync(userId, original.Id, refund.Id, It.IsAny<CancellationToken>())).ReturnsAsync(already);
        Mock<IBudgetPeriodService> budgets = new();
        IReadOnlyCollection<(Guid? CategoryId, DateTimeOffset At)>? touched = null;
        budgets.Setup(b => b.RecomputeAsync(userId, It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<(Guid?, DateTimeOffset)>>(), It.IsAny<CancellationToken>()))
            .Callback<Guid, IReadOnlyCollection<Transaction>, IReadOnlyCollection<(Guid?, DateTimeOffset)>, CancellationToken>((_, _, t, _) => touched = t)
            .ReturnsAsync([]);
        Mock<IRefundFollowUps> followUps = new();
        RefundLedger ledger = new(transactions.Object, budgets.Object, null, followUps.Object);
        Func<Task<RefundEffects>> act = () => ledger.AttachAsync(userId, original, refund, relation, null);
        string outcome = d.ExpectedString("outcome");
        if (outcome != Success)
        {
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
            refund.Relation.Should().BeNull();
            original.IsReversed.Should().Be(d.InputBool("originalReversed"));
            budgets.VerifyNoOtherCalls();
            followUps.VerifyNoOtherCalls();
            return;
        }
        RefundEffects effects = await act();
        refund.Relation.Should().Be(relation);
        refund.RelatedTransactionId.Should().Be(original.Id);
        refund.CategoryId.Should().Be(food.Id);
        original.IsReversed.Should().Be(d.Expected.GetProperty("originalReversedAfter").GetBoolean());
        if (refund.Status != TransactionStatus.Confirmed)
        {
            effects.Should().BeSameAs(RefundEffects.None);
            budgets.VerifyNoOtherCalls();
            followUps.VerifyNoOtherCalls();
            return;
        }
        followUps.Verify(f => f.OnRefundedAsync(userId, original, already + refund.AmountCents, It.IsAny<CancellationToken>()), Times.Once);
        List<(Guid?, DateTimeOffset)> expectedTouched = [(food.Id, RefundAt), (food.Id, OriginalAt)];
        touched.Should().BeEquivalentTo(expectedTouched);
        effects.TouchedDates.Should().BeEquivalentTo(expectedTouched.Select(t => DateOnly.FromDateTime(t.Item2.ToOffset(TimeSpan.FromHours(7)).DateTime)).Distinct());
    }
}
