using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class RecurringInstallmentServiceTests
{
    private readonly Guid _userId = Guid.NewGuid();
    private readonly Mock<IRecurringItemRepository> _items = new();
    private readonly Mock<ITransactionRepository> _transactions = new();
    private readonly Mock<ICacheService> _cache = new();
    private readonly RecurringInstallmentService _service;

    public RecurringInstallmentServiceTests()
    {
        _items.Setup(r => r.RunWithUserLockedAsync<It.IsAnyType>(It.IsAny<Guid>(),
                It.IsAny<Func<Task<It.IsAnyType>>>(), It.IsAny<CancellationToken>()))
            .Returns(new InvocationFunc(i => ((Delegate)i.Arguments[1]!).DynamicInvoke()!));
        _service = new(_items.Object, _transactions.Object, _cache.Object);
    }

    private RecurringItem Stored(RecurringStatus status = RecurringStatus.Active, bool hasEnd = true)
    {
        var item = new RecurringItem { Id = Guid.NewGuid(), UserId = _userId, Status = status, TotalOccurrences = hasEnd ? 12 : null,
            Direction = RecurringDirection.Outflow, Cadence = RecurringCadence.Monthly, NextDueDate = new(2027, 1, 5) };
        _items.Setup(r => r.GetAsync(item.Id, _userId, It.IsAny<CancellationToken>())).ReturnsAsync(item);
        return item;
    }

    [Theory]
    [InlineData(RecurringStatus.Active)]
    [InlineData(RecurringStatus.Paused)]
    public async Task Settle_WithoutTransaction_CompletesAnEligibleItem(RecurringStatus status)
    {
        var item = Stored(status);
        var result = await _service.SettleAsync(_userId, item.Id, null);
        result.Status.Should().Be("completed");
        item.SettledEarly.Should().BeTrue();
        item.CompletedAt.Should().NotBeNull();
        _items.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        _items.Verify(r => r.AddPayment(It.IsAny<RecurringItemPayment>()), Times.Never);
        _cache.Verify(c => c.RemoveAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Settle_CompletedItem_IsANoOp()
    {
        var item = Stored(RecurringStatus.Completed);
        (await _service.SettleAsync(_userId, item.Id, null)).Status.Should().Be("completed");
        _items.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        _cache.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task Settle_NoFinalOccurrence_IsRejected()
    {
        var item = Stored(hasEnd: false);
        var act = () => _service.SettleAsync(_userId, item.Id, null);
        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(ForecastErrorCodes.RecurringNoFinal);
        _items.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Settle_CancelledItem_IsRejected()
    {
        var item = Stored(RecurringStatus.Cancelled);
        var act = () => _service.SettleAsync(_userId, item.Id, null);
        (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ForecastErrorCodes.RecurringState);
    }

    [Fact]
    public async Task Settle_UnknownItem_IsNotFound()
    {
        var act = () => _service.SettleAsync(_userId, Guid.NewGuid(), null);
        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Theory]
    [InlineData(TransactionStatus.Draft, TransactionType.Debit)]
    [InlineData(TransactionStatus.Confirmed, TransactionType.Credit)]
    public async Task Settle_InvalidTransaction_IsRejected(TransactionStatus status, TransactionType type)
    {
        var item = Stored();
        var transaction = new Transaction { Id = Guid.NewGuid(), Status = status, TransactionType = type };
        _transactions.Setup(r => r.GetByIdAsync(transaction.Id, _userId, It.IsAny<CancellationToken>())).ReturnsAsync(transaction);
        var act = () => _service.SettleAsync(_userId, item.Id, transaction.Id);
        (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(ForecastErrorCodes.RecurringPaymentInvalid);
        _items.Verify(r => r.AddPayment(It.IsAny<RecurringItemPayment>()), Times.Never);
    }

    [Fact]
    public async Task Settle_WithConfirmedDebit_AddsSettlementPayment()
    {
        var item = Stored();
        var transaction = new Transaction { Id = Guid.NewGuid(), Status = TransactionStatus.Confirmed, TransactionType = TransactionType.Debit };
        _transactions.Setup(r => r.GetByIdAsync(transaction.Id, _userId, It.IsAny<CancellationToken>())).ReturnsAsync(transaction);
        await _service.SettleAsync(_userId, item.Id, transaction.Id);
        item.Status.Should().Be(RecurringStatus.Completed);
        item.LivePaymentCount.Should().Be(1);
        _items.Verify(r => r.AddPayment(It.Is<RecurringItemPayment>(p => p.TransactionId == transaction.Id && p.Kind == RecurringPaymentKind.Settlement)), Times.Once);
    }

    [Fact]
    public async Task Settle_AlreadyLinkedTransaction_IsRejected()
    {
        var item = Stored();
        var transaction = new Transaction { Id = Guid.NewGuid(), Status = TransactionStatus.Confirmed, TransactionType = TransactionType.Debit };
        _transactions.Setup(r => r.GetByIdAsync(transaction.Id, _userId, It.IsAny<CancellationToken>())).ReturnsAsync(transaction);
        _items.Setup(r => r.FindLivePaymentByTransactionAsync(_userId, transaction.Id, It.IsAny<CancellationToken>())).ReturnsAsync(new RecurringItemPayment());
        var act = () => _service.SettleAsync(_userId, item.Id, transaction.Id);
        (await act.Should().ThrowAsync<ConflictException>()).Which.ErrorCode.Should().Be(ForecastErrorCodes.RecurringPaymentLinked);
    }
}
