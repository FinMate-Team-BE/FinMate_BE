using System.Net;
using System.Net.Http.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, G3: trần 100 tỷ (<see cref="MoneyLimits.MaxAmountCents"/>) cũng áp cho đường thông báo. Nội dung thông báo do điện thoại của
/// chính người dùng gửi lên, nên không có trần thì một khoản "200 tỷ" làm tràn tổng của chính họ. DB giữ trần bằng một CHECK.
/// </summary>
[Collection("Integration")]
public class NotificationAmountCapTests : IClassFixture<RefundApiFactory>
{
    private readonly BankBalanceApi _api;

    public NotificationAmountCapTests(RefundApiFactory factory)
    {
        _api = new BankBalanceApi(factory);
    }

    private record Analysis(Guid NotificationLogId, string Status, Guid? DraftTransactionId);

    [Fact]
    public async Task ANotificationAboveTheCap_CreatesNoDraft()
    {
        var w = await _api.StartAsync();
        FakeAIServiceClient.SetScenario(BankBalanceApi.Vcb, new AnalyzeResponse(
            "financial", new ClassifierResult("financial", 0.97),
            new ExtractionResult(MoneyLimits.MaxAmountCents + 1, "credit", null, "Nhận tiền", DateTimeOffset.UtcNow, MoneyLimits.MaxAmountCents + 1, 0.95),
            new CategorizationResult("income", 0.95), new DuplicateResult(false, null), new ModelVersions("1", "1", "1"), 10));

        var response = await _api.Base.SendAsync(HttpMethod.Post, "/api/v1/notifications/analyze", w.S.Token, new
        {
            packageName = BankBalanceApi.Vcb, notificationTitle = "VCB", notificationBody = $"+200 ty {Guid.NewGuid():N}", receivedAt = DateTimeOffset.UtcNow,
        });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var analysis = (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<Analysis>>(RefundApi.JsonOptions))!.Data;
        analysis.DraftTransactionId.Should().BeNull();
        (await _api.BalanceAsync(w.Vcb)).Should().Be(1_000_000);
    }

    [Fact]
    public async Task TheDatabase_RefusesAnAmountAboveTheCap_AndAcceptsTheCapItself()
    {
        var w = await _api.StartAsync();

        var atCap = await InsertAsync(w, MoneyLimits.MaxAmountCents);
        var above = () => InsertAsync(w, MoneyLimits.MaxAmountCents + 1);

        atCap.Should().NotBeEmpty();
        (await above.Should().ThrowAsync<DbUpdateException>()).Which.InnerException!.Message.Should().Contain("chk_transactions_amount_range");
    }

    private Task<Guid> InsertAsync(TransferApi.Wallets w, long amount)
        => _api.Base.WithDbAsync(async db =>
        {
            var row = new Transaction
            {
                Id = Guid.NewGuid(), UserId = w.UserId, FinancialAccountId = w.Vcb, AmountCents = amount, TransactionType = TransactionType.Debit,
                Source = TransactionSource.Manual, Status = TransactionStatus.Draft, TransactedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Transactions.Add(row.WithBankEventKey(db));
            await db.SaveChangesAsync();
            return row.Id;
        });
}
