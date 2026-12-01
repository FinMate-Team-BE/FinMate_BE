using System.Net;
using FinMate.API.Controllers;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, TP1: một giao dịch không bao giờ được trỏ tới ví của người khác. Sửa một NHÁP trước đây gán thẳng ví mới mà không đọc ví,
/// nên một người chặn được người khác xoá ví và xoá cứng tài khoản (FK Restrict). Hai hàm repository chỉ lọc theo ví cũng phải lọc theo user.
/// </summary>
[Collection("Integration")]
public class TransactionCrossUserAccountTests : IClassFixture<AuthApiFactory>
{
    private readonly RefundApi _api;

    public TransactionCrossUserAccountTests(AuthApiFactory factory)
    {
        _api = new RefundApi(factory);
    }

    [Fact]
    public async Task EditingADraft_IntoAnotherUsersWallet_Returns404_AndChangesNothing()
    {
        var attacker = await _api.StartAsync();
        var victim = await _api.StartAsync();
        var draft = await _api.DraftCreditAsync(attacker, 100_000);

        var response = await _api.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{draft}", attacker.Token,
            new UpdateTransactionRequest(victim.Account, null, attacker.Income, 100_000, TransactionType.Credit, DateTimeOffset.UtcNow, "Shopee", null));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var saved = await _api.WithDbAsync(db => db.Transactions.AsNoTracking().SingleAsync(t => t.Id == draft));
        saved.FinancialAccountId.Should().Be(attacker.Account, "nháp vẫn ở ví của chính người sửa");
        (await _api.SendAsync(HttpMethod.Delete, $"/api/v1/financial-accounts/{victim.Account}", victim.Token))
            .StatusCode.Should().Be(HttpStatusCode.NoContent, "ví của nạn nhân vẫn xoá được");
    }

    [Fact]
    public async Task EditingATransferDraft_WithAnotherUsersCounterWallet_Returns404_AndChangesNothing()
    {
        var attacker = await _api.StartAsync();
        var victim = await _api.StartAsync();
        var savings = await _api.CreateAccountAsync(attacker.Token, "Ví tiết kiệm", 0);
        var draft = await InsertAsync(attacker, attacker.Account, TransactionType.Transfer, TransactionStatus.Draft, DateTimeOffset.UtcNow, counter: savings);

        var response = await _api.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{draft}", attacker.Token,
            new UpdateTransactionRequest(attacker.Account, victim.Account, null, 100_000, TransactionType.Transfer, DateTimeOffset.UtcNow, null, null));

        response.StatusCode.Should().Be(HttpStatusCode.NotFound);
        var saved = await _api.WithDbAsync(db => db.Transactions.AsNoTracking().SingleAsync(t => t.Id == draft));
        saved.CounterAccountId.Should().Be(savings);
    }

    [Fact]
    public async Task AStrayRowOfAnotherUser_DoesNotBlockDeletingMyWallet()
    {
        var owner = await _api.StartAsync();
        var stranger = await _api.StartAsync();
        await InsertAsync(stranger, owner.Account, TransactionType.Debit, TransactionStatus.Draft, DateTimeOffset.UtcNow);

        var response = await _api.SendAsync(HttpMethod.Delete, $"/api/v1/financial-accounts/{owner.Account}", owner.Token);

        response.StatusCode.Should().Be(HttpStatusCode.NoContent, "chỉ giao dịch của chính chủ ví mới chặn được việc xoá ví");
    }

    [Fact]
    public async Task AStrayLaterRowOfAnotherUser_DoesNotStopMyWalletAdoptingTheBankBalance()
    {
        var owner = await _api.StartAsync();
        var stranger = await _api.StartAsync();
        var now = DateTimeOffset.UtcNow;
        await InsertAsync(stranger, owner.Account, TransactionType.Debit, TransactionStatus.Confirmed, now.AddMinutes(-1));
        var draft = await InsertAsync(owner, owner.Account, TransactionType.Debit, TransactionStatus.Draft, now.AddMinutes(-10), balanceAfter: 4_321_000);

        (await _api.ConfirmAsync(owner, draft)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await _api.BalanceAsync(owner.Account)).Should().Be(4_321_000, "giao dịch của người khác không phải 'giao dịch mới hơn' của ví này");
    }

    private Task<Guid> InsertAsync(
        RefundApi.Session session, Guid account, TransactionType type, TransactionStatus status, DateTimeOffset at, Guid? counter = null, long? balanceAfter = null)
        => _api.WithDbAsync(async db =>
        {
            var userId = await db.FinancialAccounts.Where(a => a.Id == session.Account).Select(a => a.UserId).SingleAsync();
            var row = new Transaction
            {
                Id = Guid.NewGuid(),
                UserId = userId,
                FinancialAccountId = account,
                CounterAccountId = counter,
                AmountCents = 100_000,
                TransactionType = type,
                Source = type == TransactionType.Transfer ? TransactionSource.Manual : TransactionSource.Notification,
                Status = status,
                TransactedAt = at,
                BalanceAfterCents = balanceAfter,
                CreatedAt = at,
                UpdatedAt = at,
            };
            db.Transactions.Add(row.WithBankEventKey(db));
            await db.SaveChangesAsync();
            return row.Id;
        });
}
