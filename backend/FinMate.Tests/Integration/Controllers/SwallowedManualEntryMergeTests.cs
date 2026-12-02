using System.Net;
using FinMate.API.Controllers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Đo F1/F2 của ultrareview PR #55 (giới hạn "nhập tay bị nuốt"): hai đường gộp × khoản nhập tay đã xác nhận TRƯỚC / SAU lần ví lấy số ngân hàng.
/// Kỳ vọng ở đây là số đúng (ví = số ngân hàng); mỗi đường hiện chỉ đúng ở một thứ tự. Chủ sản phẩm chọn giữ nguyên ở PR #55 (2026-12-02); ba test
/// đỏ để Skip tới PR sau (confirmed_at + bank_balance_adopted_at), test đang xanh chạy bình thường. Bảng kết quả trên PR #55 và trên origin/main ở
/// docs/superpowers/plans/2026-12-01-transactions-review.md, mục "Đo F1/F2".
/// </summary>
[Collection("Integration")]
public class SwallowedManualEntryMergeTests : IClassFixture<RefundApiFactory>
{
    private const string Pending = "giới hạn đã biết, sửa bằng confirmed_at + bank_balance_adopted_at (PR sau)";

    private readonly BankBalanceApi _api;
    private readonly DateTimeOffset _t0 = DateTimeOffset.UtcNow.AddHours(-3);

    public SwallowedManualEntryMergeTests(RefundApiFactory factory) => _api = new BankBalanceApi(factory);

    private async Task<Guid> SpendAsync(TransferApi.Wallets w, long amount, DateTimeOffset at)
    {
        var response = await _api.Base.SendAsync(HttpMethod.Post, "/api/v1/transactions", w.S.Token,
            new CreateManualTransactionRequest(w.Vcb, w.S.Shopping, amount, FinMate.Domain.Enums.TransactionType.Debit, at, "Ghi tay", null));
        response.StatusCode.Should().Be(HttpStatusCode.Created);
        return (await RefundApi.DataAsync(response)).Id;
    }

    private async Task MergeAsync(TransferApi.Wallets w, Guid a, Guid b)
    {
        var response = await _api.Transfer.Dup.MergeAsync(w.S, a, b);
        response.StatusCode.Should().Be(HttpStatusCode.OK, await response.Content.ReadAsStringAsync());
    }

    /// <summary>F2, thứ tự 1: nhập tay 100.000 xác nhận trước; thông báo 50.000 sau đó báo còn 850.000 (đã gồm 100.000). Gộp nhập tay với nháp thông báo của nó.</summary>
    [Fact(Skip = Pending)]
    public async Task MoveMoney_ManualConfirmedBeforeTheBankBalance_EndsAtTheBankBalance()
    {
        var w = await _api.StartAsync();
        var manual = await SpendAsync(w, 100_000, _t0.AddMinutes(-10));
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 50_000, _t0, _t0, 850_000));
        var notice = await _api.NotifyAsync(w, 100_000, _t0.AddMinutes(-10), _t0.AddMinutes(-9), 900_000);
        (await _api.BalanceAsync(w.Vcb)).Should().Be(850_000);

        await MergeAsync(w, manual, notice);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(850_000);
    }

    /// <summary>F2, thứ tự 2: ví lấy số 800.000 trước; nhập tay 100.000 (sự kiện trước mốc) xác nhận sau, ví 700.000. Gộp với nháp thông báo của nó.</summary>
    [Fact(Skip = Pending)]
    public async Task MoveMoney_ManualConfirmedAfterTheBankBalance_EndsAtTheBankBalance()
    {
        var w = await _api.StartAsync();
        await _api.ConfirmAsync(w, await _api.NotifyAsync(w, 200_000, _t0, _t0, 800_000));
        var manual = await SpendAsync(w, 100_000, _t0.AddMinutes(-10));
        var notice = await _api.NotifyAsync(w, 100_000, _t0.AddMinutes(-10), _t0.AddMinutes(-9), 900_000);
        (await _api.BalanceAsync(w.Vcb)).Should().Be(700_000);

        await MergeAsync(w, manual, notice);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(800_000);
    }

    /// <summary>F1, thứ tự 1 (= T22): chuyển ví tay 500.000 ghi trước; thông báo tiền ra 510.000 báo còn 490.000 được xác nhận sau.</summary>
    [Fact]   // xanh trên PR #55 (cùng ca với T22): chạy bình thường
    public async Task MergeIntoTransfer_TransferRecordedBeforeTheBankBalance_EndsAtTheBankBalance()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 500_000, _t0.AddMinutes(-10));
        var notice = await _api.NotifyAsync(w, 510_000, _t0, _t0, 490_000);
        await _api.ConfirmAsync(w, notice);
        (await _api.BalanceAsync(w.Vcb)).Should().Be(490_000);

        await MergeAsync(w, transfer, notice);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(490_000);
        (await _api.BalanceAsync(w.Momo)).Should().Be(500_000);
    }

    /// <summary>
    /// F1, thứ tự 2: thông báo tiền ra 405.000 báo còn 595.000 xác nhận trước; chuyển ví tay 400.000 (cùng sự kiện, giờ trước mốc) ghi sau, ví 195.000.
    /// (Số khác thứ tự 1 vì ví phải đủ tiền cho chuyển ví ghi sau.)
    /// </summary>
    [Fact(Skip = Pending)]
    public async Task MergeIntoTransfer_TransferRecordedAfterTheBankBalance_EndsAtTheBankBalance()
    {
        var w = await _api.StartAsync(vcb: 1_000_000, momo: 0);
        var notice = await _api.NotifyAsync(w, 405_000, _t0, _t0, 595_000);
        await _api.ConfirmAsync(w, notice);
        var transfer = await _api.Transfer.ManualTransferAsync(w, w.Vcb, w.Momo, 400_000, _t0.AddMinutes(-10));
        (await _api.BalanceAsync(w.Vcb)).Should().Be(195_000);

        await MergeAsync(w, transfer, notice);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(595_000);
        (await _api.BalanceAsync(w.Momo)).Should().Be(400_000);
    }
}
