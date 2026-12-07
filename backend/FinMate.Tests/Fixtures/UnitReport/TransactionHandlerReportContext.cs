using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions.Duplicates;
using FinMate.Application.Transactions.Refunds;
using FinMate.Application.Transactions.Transfers;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using FluentValidation;
using Moq;

namespace FinMate.Tests.Fixtures.UnitReport;

internal sealed class TransactionHandlerReportContext
{
    public Guid UserId { get; } = Guid.Parse("11111111-1111-1111-1111-111111111111");
    public Mock<ITransactionRepository> Transactions { get; } = new();
    public Mock<IFinancialAccountRepository> Accounts { get; } = new();
    public Mock<ICategoryRepository> Categories { get; } = new();
    public Mock<IRefundLedger> Ledger { get; } = new();
    public Mock<IBudgetAlertNotifier> Alerts { get; } = new();
    public Mock<ICacheService> Cache { get; } = new();
    public Mock<IDuplicateDetector> Duplicates { get; } = new();
    public Mock<IReceiptScanRepository> Receipts { get; } = new();
    public Mock<IQrTransferRepository> Qr { get; } = new();
    public Mock<IAnomalyRepository> Anomalies { get; } = new();
    public Mock<IMergeSnapshotRepository> Snapshots { get; } = new();
    public Mock<ISystemConfigProvider> Config { get; } = new();
    public Mock<IAIServiceClient> Ai { get; } = new();
    public FinancialAccount From { get; }
    public FinancialAccount To { get; }
    public Transaction A { get; }
    public Transaction B { get; }

    public TransactionHandlerReportContext()
    {
        From = new FinancialAccount { Id = Guid.NewGuid(), UserId = UserId, BalanceCents = 1_000_000 };
        To = new FinancialAccount { Id = Guid.NewGuid(), UserId = UserId, BalanceCents = 1_000_000 };
        A = Row(TransactionStatus.Confirmed); B = Row(TransactionStatus.Draft); B.CreatedAt = A.CreatedAt.AddMinutes(1);
        TransactionReportSetup.ConfigureLocks(Transactions, A, B);
        Accounts.Setup(a => a.GetByIdAsync(From.Id, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(From);
        Accounts.Setup(a => a.GetByIdAsync(To.Id, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(To);
        Anomalies.Setup(a => a.GetForTransactionsAsync(UserId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        Duplicates.Setup(d => d.ViewAsync(UserId, It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<Guid, DuplicateView>());
        Ledger.Setup(l => l.RecomputeAsync(UserId, It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<RefundScopeSnapshot>>(), It.IsAny<CancellationToken>())).ReturnsAsync(RefundEffects.None);
        Config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        Transactions.Setup(t => t.ListTransferProbesAsync(It.IsAny<TransferProbeQuery>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private Transaction Row(TransactionStatus status) => new() { Id = Guid.NewGuid(), UserId = UserId, FinancialAccountId = From.Id,
        AmountCents = 50_000, TransactionType = TransactionType.Debit, Source = TransactionSource.Manual, Status = status,
        CreatedAt = DateTimeOffset.UnixEpoch, TransactedAt = DateTimeOffset.UnixEpoch };

    public void ReadA(bool exists = true) => Transactions.Setup(t => t.GetByIdAsync(A.Id, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(exists ? A : null);

    public void AssertNoWrite()
    {
        Transactions.Verify(t => t.UpdateAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
        Transactions.Verify(t => t.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
        From.BalanceCents.Should().Be(1_000_000); To.BalanceCents.Should().Be(1_000_000);
    }

    public static async Task AssertErrorAsync(Func<Task> act, UnitReportCaseData data)
    {
        if (data.ExpectedString("outcome") == "NotFoundException") await act.Should().ThrowAsync<NotFoundException>();
        else if (data.ExpectedString("outcome") == "ValidationException") await act.Should().ThrowAsync<ValidationException>();
        else (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(data.ExpectedString("errorCode"));
    }
}
