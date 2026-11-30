using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Tests.Integration.Backtest;

/// <summary>BR-SAFE-26 luật 1: dữ liệu dự báo phải mang theo khoản định kỳ mà giao dịch đã được liên kết trả; liên kết đã xoá thì không.</summary>
public class ForecastDataPaymentLinkTests : IClassFixture<ReceiptScanDbFixture>
{
    private readonly ReceiptScanDbFixture _fixture;

    public ForecastDataPaymentLinkTests(ReceiptScanDbFixture fixture) => _fixture = fixture;

    [Fact]
    public async Task OnlyALivePaymentLinkMarksTheTransaction()
    {
        await using var db = _fixture.NewContext(_fixture.ConnectionStringFor($"paylink_{Guid.NewGuid():N}"));
        await db.Database.MigrateAsync();
        var now = DateTimeOffset.UtcNow;
        var day = new DateOnly(2026, 10, 5);
        var user = new User { Id = Guid.NewGuid(), Email = "paylink@test.local", DisplayName = "Link", Role = UserRole.User, CreatedAt = now, UpdatedAt = now };
        var wallet = new FinancialAccount { Id = Guid.NewGuid(), UserId = user.Id, AccountType = AccountType.Bank, AccountName = "Ví", CreatedAt = now, UpdatedAt = now };
        var item = new RecurringItem
        {
            Id = Guid.NewGuid(), UserId = user.Id, Direction = RecurringDirection.Outflow, Name = "tiền nhà", AmountCents = 5_000_000,
            Cadence = RecurringCadence.Monthly, NextDueDate = day.AddMonths(1), Status = RecurringStatus.Active, Source = RecurringSource.Manual,
            CreatedAt = now, UpdatedAt = now,
        };
        Transaction Debit() => new()
        {
            Id = Guid.NewGuid(), UserId = user.Id, FinancialAccountId = wallet.Id, AmountCents = 5_000_000, TransactionType = TransactionType.Debit,
            Source = TransactionSource.Manual, Status = TransactionStatus.Confirmed, TransactedAt = new DateTimeOffset(2026, 10, 5, 5, 0, 0, TimeSpan.Zero),
            CreatedAt = now, UpdatedAt = now,
        };
        var (linked, unlinked, removed) = (Debit(), Debit(), Debit());
        db.Users.Add(user);
        db.FinancialAccounts.Add(wallet);
        db.RecurringItems.Add(item);
        db.Transactions.AddRange(linked, unlinked, removed);
        db.Set<RecurringItemPayment>().AddRange(
            new RecurringItemPayment { Id = Guid.NewGuid(), UserId = user.Id, RecurringItemId = item.Id, TransactionId = linked.Id, DueDate = day, Kind = RecurringPaymentKind.Manual, CreatedAt = now },
            new RecurringItemPayment { Id = Guid.NewGuid(), UserId = user.Id, RecurringItemId = item.Id, TransactionId = removed.Id, DueDate = day.AddMonths(-1), Kind = RecurringPaymentKind.Manual, CreatedAt = now, DeletedAt = now });
        await db.SaveChangesAsync();

        var rows = await new ForecastDataRepository(db).GetTransactionsAsync(user.Id, day, day);

        rows.ToDictionary(r => r.Id, r => r.PaidRecurringItemId).Should().BeEquivalentTo(
            new Dictionary<Guid, Guid?> { [linked.Id] = item.Id, [unlinked.Id] = null, [removed.Id] = null });
    }
}
