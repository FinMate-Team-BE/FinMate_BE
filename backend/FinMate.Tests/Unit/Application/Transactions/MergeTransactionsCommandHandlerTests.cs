using FinMate.Application.Transactions.Commands;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class MergeTransactionsCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function29", typeof(MergeTransactionsCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        TransactionHandlerReportContext c = new();
        c.A.Status = Enum.Parse<TransactionStatus>(data.InputString("aStatus")); c.B.Status = Enum.Parse<TransactionStatus>(data.InputString("bStatus"));
        c.B.AmountCents = data.Input.GetProperty("bAmountCents").GetInt64();
        if (data.InputBool("replay")) { c.B.MergedIntoTransactionId = c.A.Id; c.B.DeletedAt = DateTimeOffset.UnixEpoch; }
        if (data.InputBool("deleted")) c.A.DeletedAt = DateTimeOffset.UnixEpoch;
        if (data.InputBool("mergedElsewhere")) c.B.MergedIntoTransactionId = Guid.NewGuid();
        if (data.InputBool("groupLinked")) c.B.GroupFundEntryId = Guid.NewGuid();
        MergeTransactionsCommand command = new(c.UserId, c.A.Id, data.InputBool("self") ? c.A.Id : c.B.Id, data.InputBool("foreignCategory") ? Guid.NewGuid() : null);
        MergeTransactionsCommandHandler handler = new(c.Transactions.Object, c.Accounts.Object, c.Categories.Object, c.Qr.Object,
            c.Receipts.Object, c.Anomalies.Object, c.Ledger.Object, c.Ai.Object, c.Duplicates.Object, c.Alerts.Object, c.Cache.Object);
        if (data.ExpectedString("outcome") != "Success") { await TransactionHandlerReportContext.AssertErrorAsync(() => handler.HandleAsync(command), data); c.AssertNoWrite(); return; }
        var result = await handler.HandleAsync(command);
        result.Id.Should().Be(c.A.Id);
        if (data.InputBool("replay")) { c.AssertNoWrite(); return; }
        c.A.Status.Should().Be(TransactionStatus.Confirmed); c.B.DeletedAt.Should().NotBeNull(); c.B.MergedIntoTransactionId.Should().Be(c.A.Id);
        c.From.BalanceCents.Should().Be(data.Expected.GetProperty("balanceCents").GetInt64());
        c.Transactions.Verify(t => t.UpdateAsync(c.A, It.IsAny<CancellationToken>()), Times.Once);
        c.Ledger.Verify(l => l.RecomputeAsync(c.UserId, It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<RefundScopeSnapshot>>(), It.IsAny<CancellationToken>()), Times.Once);
        c.Receipts.Verify(r => r.MoveLinkAsync(c.UserId, c.B.Id, c.A.Id, It.IsAny<CancellationToken>()), Times.Once);
    }
}
