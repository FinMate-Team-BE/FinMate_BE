using System.Net;
using FinMate.API.Controllers;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, bước 2: khoá sự kiện ngân hàng (<c>bank_transacted_at</c>, <c>bank_received_at</c>, <c>bank_package_name</c>) được ghi lúc tạo
/// nháp từ thông báo, không đổi khi người dùng sửa ngày, và đi theo sự kiện qua gộp, chuyển đổi và lãi tách.
/// </summary>
[Collection("Integration")]
public class BankEventKeyTests : IClassFixture<RefundApiFactory>
{
    private readonly BankBalanceApi _api;

    public BankEventKeyTests(RefundApiFactory factory)
    {
        _api = new BankBalanceApi(factory);
    }

    private static DateTimeOffset Ago(int minutes) => DateTimeOffset.UtcNow.AddMinutes(-minutes);

    [Fact]
    public async Task ADraftFromANotification_CarriesTheBankEventKey()
    {
        var w = await _api.StartAsync();
        var (bankAt, receivedAt) = (Ago(60), Ago(59));

        var draft = await _api.NotifyAsync(w, 100_000, bankAt, receivedAt, 900_000);

        var row = await _api.RowAsync(draft);
        row.BankTransactedAt.Should().BeCloseTo(bankAt, TimeSpan.FromMilliseconds(1));
        row.BankReceivedAt.Should().BeCloseTo(receivedAt, TimeSpan.FromMilliseconds(1));
        row.BankPackageName.Should().Be(BankBalanceApi.Vcb);
    }

    [Fact]
    public async Task WithoutABankTime_TheKeyFallsBackToTheReceivedTime()
    {
        var w = await _api.StartAsync();
        var receivedAt = Ago(30);

        var draft = await _api.NotifyAsync(w, 100_000, bankAt: null, receivedAt, 900_000);

        (await _api.RowAsync(draft)).BankTransactedAt.Should().BeCloseTo(receivedAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task EditingTheDate_KeepsTheBankTime()
    {
        var w = await _api.StartAsync();
        var bankAt = Ago(60);
        var draft = await _api.NotifyAsync(w, 100_000, bankAt, Ago(59), 900_000);
        var cat = (await _api.RowAsync(draft)).CategoryId;

        var response = await _api.Base.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{draft}", w.S.Token,
            new UpdateTransactionRequest(w.Vcb, null, cat, 100_000, TransactionType.Debit, Ago(10), null, null));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var row = await _api.RowAsync(draft);
        row.TransactedAt.Should().BeCloseTo(Ago(10), TimeSpan.FromSeconds(30));
        row.BankTransactedAt.Should().BeCloseTo(bankAt, TimeSpan.FromMilliseconds(1));
    }

    [Fact]
    public async Task MergingAManualSurvivorWithANotification_MovesTheKeyAndTheLog()
    {
        var w = await _api.StartAsync();
        var manual = await _api.Base.SendAsync(HttpMethod.Post, "/api/v1/transactions", w.S.Token,
            new CreateManualTransactionRequest(w.Vcb, w.S.Shopping, 100_000, TransactionType.Debit, Ago(62), "Cửa hàng", null));
        var manualId = (await RefundApi.DataAsync(manual)).Id;
        var bankAt = Ago(60);
        var notice = await _api.NotifyAsync(w, 100_000, bankAt, Ago(59), 900_000);
        var log = (await _api.RowAsync(notice)).NotificationLogId;

        (await _api.Transfer.Dup.MergeAsync(w.S, manualId, notice)).StatusCode.Should().Be(HttpStatusCode.OK);

        var survivor = await _api.RowAsync(manualId);
        survivor.NotificationLogId.Should().Be(log);
        survivor.BankTransactedAt.Should().BeCloseTo(bankAt, TimeSpan.FromMilliseconds(1));
        survivor.BankPackageName.Should().Be(BankBalanceApi.Vcb);
    }

    [Fact]
    public async Task ConvertingAPair_KeepsAKeyOnTheSurvivor()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var debit = await _api.NotifyAsync(w, 200_000, Ago(60), Ago(59), 800_000, hint: "transfer");
        var credit = await _api.NotifyAsync(w, 200_000, Ago(60), Ago(58), 200_000, type: "credit", package: BankBalanceApi.Momo, hint: "transfer");

        var response = await _api.Transfer.ConvertAsync(w.S, debit, w.Momo, credit);
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var transfer = (await TransferApi.ConversionAsync(response)).Transfer;
        (await _api.RowAsync(transfer.Id)).BankTransactedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task SplitInterest_CarriesTheKeyOfItsPrincipal()
    {
        var w = await _api.StartAsync(vcb: 10_000_000);
        var loan = await _api.BorrowAsync(w);
        var bankAt = Ago(60);
        var draft = await _api.NotifyAsync(w, 2_060_000, bankAt, Ago(59), 7_940_000, hint: "debt_repayment");

        await _api.ConfirmAsync(w, draft, new { loanId = loan });

        var interest = await _api.RowAsync(await _api.InterestOfAsync(draft));
        interest.BankTransactedAt.Should().BeCloseTo(bankAt, TimeSpan.FromMilliseconds(1));
        interest.BankReceivedAt.Should().Be((await _api.RowAsync(draft)).BankReceivedAt);
        interest.BankPackageName.Should().Be(BankBalanceApi.Vcb);
    }

    [Fact]
    public async Task TheDatabase_RefusesANotificationRowWithoutAKey()
    {
        var w = await _api.StartAsync();

        var insert = () => _api.Base.WithDbAsync(async db =>
        {
            db.Transactions.Add(new FinMate.Domain.Entities.Transaction
            {
                Id = Guid.NewGuid(), UserId = w.UserId, FinancialAccountId = w.Vcb, AmountCents = 1_000, TransactionType = TransactionType.Debit,
                Source = TransactionSource.Notification, Status = TransactionStatus.Draft, TransactedAt = DateTimeOffset.UtcNow,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync();
        });

        (await insert.Should().ThrowAsync<Microsoft.EntityFrameworkCore.DbUpdateException>())
            .Which.InnerException!.Message.Should().Contain("chk_transactions_bank_event_key");
    }
}
