using FinMate.Application.Transactions.Commands;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class ConvertToTransferCommandHandlerTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function33", typeof(ConvertToTransferCommandHandlerTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        TransactionHandlerReportContext c = new(); Prepare(c, data);
        Guid counter = data.InputBool("sameAccount") ? c.From.Id : c.To.Id;
        ConvertToTransferCommand command = new(c.UserId, c.A.Id, counter, data.InputBool("paired") ? c.B.Id : null);
        ConvertToTransferCommandHandler handler = new(c.Transactions.Object, c.Accounts.Object, c.Categories.Object, c.Anomalies.Object,
            c.Snapshots.Object, c.Ledger.Object, c.Config.Object, c.Alerts.Object, c.Cache.Object);
        if (data.ExpectedString("outcome") != "Success") { await TransactionHandlerReportContext.AssertErrorAsync(() => handler.HandleAsync(command), data); c.AssertNoWrite(); return; }
        var result = await handler.HandleAsync(command);
        result.Transfer.Id.Should().Be(c.A.Id); c.A.TransactionType.Should().Be(TransactionType.Transfer);
        c.A.Status.Should().Be(TransactionStatus.Confirmed); c.A.CategoryId.Should().BeNull();
        c.From.BalanceCents.Should().Be(data.Expected.GetProperty("fromBalanceCents").GetInt64());
        c.To.BalanceCents.Should().Be(data.Expected.GetProperty("toBalanceCents").GetInt64());
        c.Transactions.Verify(t => t.UpdateAsync(c.A, It.IsAny<CancellationToken>()), data.InputBool("replay") ? Times.Never() : Times.Once());
        if (data.InputBool("paired")) { c.B.MergedIntoTransactionId.Should().Be(c.A.Id); c.B.DeletedAt.Should().NotBeNull(); result.Fee.Should().NotBeNull(); }
        else result.Fee.Should().BeNull();
    }

    private static void Prepare(TransactionHandlerReportContext c, UnitReportCaseData data)
    {
        c.A.TransactionType = Enum.Parse<TransactionType>(data.InputString("transactionType"));
        c.A.Status = Enum.Parse<TransactionStatus>(data.InputString("status"));
        if (data.InputBool("deleted")) c.A.DeletedAt = DateTimeOffset.UnixEpoch;
        if (data.InputBool("groupLinked")) c.A.GroupFundEntryId = Guid.NewGuid();
        if (data.InputBool("replay")) { c.A.TransactionType = TransactionType.Transfer; c.A.CounterAccountId = c.To.Id; }
        if (!data.InputBool("counterExists")) c.Accounts.Setup(a => a.GetByIdAsync(c.To.Id, c.UserId, It.IsAny<CancellationToken>())).ReturnsAsync((FinancialAccount?)null);
        c.B.TransactionType = TransactionType.Credit; c.B.FinancialAccountId = c.To.Id; c.B.AmountCents = data.Input.GetProperty("pairedAmountCents").GetInt64();
        c.Categories.Setup(r => r.GetSystemBySlugAsync("other", It.IsAny<CancellationToken>())).ReturnsAsync(new Category { Id = Guid.NewGuid(), Slug = "other" });
    }
}
