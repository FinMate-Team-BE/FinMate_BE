using FinMate.Application.Transactions.Commands;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class RelatedTransactionCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> LinkCases => UnitReportCaseData.Ids("Function24", typeof(RelatedTransactionCommandHandlerTests).FullName!);
    public static IEnumerable<object[]> UnlinkCases => UnitReportCaseData.Ids("Function25", typeof(RelatedTransactionCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(LinkCases))]
    public async Task Link_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        TransactionHandlerReportContext c = new(); c.A.TransactionType = TransactionType.Credit; c.B.Status = TransactionStatus.Confirmed; c.ReadA(data.InputBool("transactionExists"));
        c.A.GroupFundEntryId = data.InputBool("groupLinked") ? Guid.NewGuid() : null;
        c.A.RelatedTransactionId = data.InputBool("alreadyLinked") ? Guid.NewGuid() : null;
        bool orphan = data.InputBool("orphan");
        Category category = new() { Id = Guid.NewGuid(), Slug = "shopping", UserId = data.InputBool("foreignCategory") ? Guid.NewGuid() : null };
        c.Categories.Setup(r => r.GetByIdAsync(category.Id, It.IsAny<CancellationToken>())).ReturnsAsync(category);
        c.Ledger.Setup(l => l.AttachAsync(c.UserId, c.B, c.A, It.IsAny<TransactionRelation>(), It.IsAny<RefundScopeSnapshot?>(), It.IsAny<CancellationToken>())).ReturnsAsync(RefundEffects.None);
        c.Ledger.Setup(l => l.MarkOrphanAsync(c.UserId, c.A, category, It.IsAny<RefundScopeSnapshot?>(), It.IsAny<CancellationToken>())).ReturnsAsync(RefundEffects.None);
        RelatedTransactionCommandHandler handler = new(c.Transactions.Object, c.Categories.Object, c.Ledger.Object, c.Alerts.Object, c.Cache.Object);
        LinkRelatedTransactionCommand command = new(c.UserId, c.A.Id, orphan ? null : c.B.Id, Enum.Parse<TransactionRelation>(data.InputString("relation")), category.Id);
        if (data.ExpectedString("outcome") != "Success") { await TransactionHandlerReportContext.AssertErrorAsync(() => handler.HandleAsync(command), data); c.AssertNoWrite(); return; }
        var result = await handler.HandleAsync(command);
        result.Id.Should().Be(c.A.Id); c.Transactions.Verify(t => t.UpdateAsync(c.A, It.IsAny<CancellationToken>()), Times.Once);
        if (orphan) c.Ledger.Verify(l => l.MarkOrphanAsync(c.UserId, c.A, category, It.IsAny<RefundScopeSnapshot?>(), It.IsAny<CancellationToken>()), Times.Once);
        else c.Ledger.Verify(l => l.AttachAsync(c.UserId, c.B, c.A, command.Relation, It.IsAny<RefundScopeSnapshot?>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(UnlinkCases))]
    public async Task Unlink_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        TransactionHandlerReportContext c = new(); c.A.TransactionType = TransactionType.Credit; c.B.Status = TransactionStatus.Confirmed; c.ReadA(data.InputBool("transactionExists"));
        c.A.Relation = data.InputBool("hasRelation") ? TransactionRelation.Refund : null;
        c.A.RelatedTransactionId = data.InputBool("hasOriginal") ? c.B.Id : null;
        Category income = new() { Id = Guid.NewGuid(), Slug = "income" };
        c.Categories.Setup(r => r.GetSystemBySlugAsync(RefundPolicy.IncomeSlug, It.IsAny<CancellationToken>())).ReturnsAsync(income);
        c.Ledger.Setup(l => l.DetachAsync(c.UserId, It.IsAny<Transaction?>(), c.A, income, It.IsAny<CancellationToken>())).ReturnsAsync(RefundEffects.None);
        RelatedTransactionCommandHandler handler = new(c.Transactions.Object, c.Categories.Object, c.Ledger.Object, c.Alerts.Object, c.Cache.Object);
        if (data.ExpectedString("outcome") != "Success") { await TransactionHandlerReportContext.AssertErrorAsync(() => handler.HandleAsync(new UnlinkRelatedTransactionCommand(c.UserId, c.A.Id)), data); c.AssertNoWrite(); return; }
        var result = await handler.HandleAsync(new UnlinkRelatedTransactionCommand(c.UserId, c.A.Id));
        result.Id.Should().Be(c.A.Id);
        c.Transactions.Verify(t => t.UpdateAsync(c.A, It.IsAny<CancellationToken>()), data.InputBool("hasRelation") ? Times.Once() : Times.Never());
        if (data.InputBool("hasRelation")) c.Ledger.Verify(l => l.DetachAsync(c.UserId, data.InputBool("hasOriginal") ? c.B : null, c.A, income, It.IsAny<CancellationToken>()), Times.Once);
        else c.Ledger.VerifyNoOtherCalls();
    }
}
