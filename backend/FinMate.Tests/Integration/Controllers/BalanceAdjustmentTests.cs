using System.Net;
using FinMate.Application.Common;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, Q1: <c>POST /financial-accounts/{id}/balance-adjustments</c>. Không tạo giao dịch; ghi số dư mới, bỏ mốc số dư ngân hàng (thông
/// báo sau lấy số lại từ đầu), ghi audit số dư cũ và mới (không ghi ghi chú). Chủ ví mới gọi được.
/// </summary>
[Collection("Integration")]
public class BalanceAdjustmentTests : IClassFixture<RefundApiFactory>
{
    private readonly RefundApiFactory _factory;
    private readonly BankBalanceApi _api;

    public BalanceAdjustmentTests(RefundApiFactory factory)
    {
        _factory = factory;
        _api = new BankBalanceApi(factory);
    }

    private Task<HttpResponseMessage> AdjustAsync(TransferApi.Wallets w, Guid account, long target)
        => _api.Base.SendAsync(HttpMethod.Post, $"/api/v1/financial-accounts/{account}/balance-adjustments", w.S.Token,
            new { targetBalanceCents = target });

    [Fact]
    public async Task Adjusting_SetsTheBalance_MovesTheBankAnchorToTheAdjustment_AndCreatesNoTransaction()
    {
        var w = await _api.StartAsync();
        var anchor = await _api.NotifyAsync(w, 200_000, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(-1), 800_000);
        await _api.ConfirmAsync(w, anchor);
        var before = await _api.Base.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == w.UserId));

        var response = await AdjustAsync(w, w.Vcb, 812_345);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        (await _api.BalanceAsync(w.Vcb)).Should().Be(812_345);
        (await _api.WalletAsync(w.Vcb)).Covers(await _api.RowAsync(anchor)).Should().BeTrue("mốc dời tới thời điểm điều chỉnh: sự kiện cũ hơn đã gồm trong số vừa đặt");
        (await _api.Base.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == w.UserId))).Should().Be(before, "không tạo giao dịch");
    }

    [Fact]
    public async Task Adjusting_WritesAnAuditOfTheWalletAndTheOldAndNewBalance_Only()
    {
        var w = await _api.StartAsync();

        // Một trường "note" do app cũ gửi lên bị bỏ qua: không nhận, không lưu.
        var response = await _api.Base.SendAsync(HttpMethod.Post, $"/api/v1/financial-accounts/{w.Vcb}/balance-adjustments", w.S.Token,
            new { targetBalanceCents = -5_000, note = "ghi chú riêng tư 123" });
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        var audit = await _api.Base.WithDbAsync(db => db.AuditLogs.AsNoTracking()
            .SingleAsync(a => a.UserId == w.UserId && a.EventType == AuditEvents.FinancialAccountBalanceAdjusted));
        var metadata = System.Text.Json.JsonDocument.Parse(audit.Metadata!).RootElement;
        metadata.EnumerateObject().Select(p => p.Name).Should().BeEquivalentTo("accountId", "oldBalanceCents", "newBalanceCents");
        metadata.GetProperty("oldBalanceCents").GetInt64().Should().Be(1_000_000);
        metadata.GetProperty("newBalanceCents").GetInt64().Should().Be(-5_000);
        audit.Metadata.Should().NotContain("ghi chú riêng tư");
    }

    [Fact]
    public async Task AnotherUsersWallet_Returns404_AndChangesNothing()
    {
        var owner = await _api.StartAsync();
        var stranger = await _api.StartAsync();

        (await AdjustAsync(stranger, owner.Vcb, 1)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        (await _api.BalanceAsync(owner.Vcb)).Should().Be(1_000_000);
    }

    [Theory]
    [InlineData(MoneyLimits.MaxAmountCents + 1)]
    [InlineData(-MoneyLimits.MaxAmountCents - 1)]
    public async Task OutOfRangeTargets_Return400(long target)
    {
        var w = await _api.StartAsync();

        (await AdjustAsync(w, w.Vcb, target)).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(1_000_000);
    }

    [Fact]
    public async Task TheCapsThemselves_AreAccepted()
    {
        var w = await _api.StartAsync();

        (await AdjustAsync(w, w.Vcb, MoneyLimits.MaxAmountCents)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await AdjustAsync(w, w.Vcb, -MoneyLimits.MaxAmountCents)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task TheRateLimit_IsPerUser()
    {
        await using var limited = _factory.WithWebHostBuilder(b => b.UseSetting("RATE_LIMIT_BALANCE_ADJUSTMENT_PER_MINUTE", "2"));
        var api = new RefundApi(limited);
        var (first, second) = (await api.StartAsync(), await api.StartAsync());
        Task<HttpResponseMessage> Adjust(RefundApi.Session s) => api.SendAsync(HttpMethod.Post, $"/api/v1/financial-accounts/{s.Account}/balance-adjustments", s.Token,
            new { targetBalanceCents = 1_000 });

        (await Adjust(first)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Adjust(first)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await Adjust(first)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
        (await Adjust(second)).StatusCode.Should().Be(HttpStatusCode.OK, "người khác có hạn mức riêng");
    }

    /// <summary>Greptile PR #55: thiếu trường (hoặc gõ sai tên) không được hiểu là số dư 0, vì đó là ghi đè số dư và bỏ mốc ngân hàng.</summary>
    [Theory]
    [InlineData("{}")]
    [InlineData("{\"targetBalanceCent\": 5000}")]
    [InlineData("{\"targetBalanceCents\": null}")]
    public async Task AMissingOrMisspelledTarget_Returns400_AndChangesNothing(string body)
    {
        var w = await _api.StartAsync();
        var anchor = await _api.NotifyAsync(w, 200_000, DateTimeOffset.UtcNow.AddHours(-1), DateTimeOffset.UtcNow.AddHours(-1), 800_000);
        await _api.ConfirmAsync(w, anchor);
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/v1/financial-accounts/{w.Vcb}/balance-adjustments")
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", w.S.Token);

        var response = await _api.Base.Client.SendAsync(request);

        response.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await response.Content.ReadAsStringAsync()).Should().Contain("VALIDATION_ERROR").And.ContainEquivalentOf("targetBalanceCents", "lỗi nói rõ thiếu trường nào");
        (await _api.BalanceAsync(w.Vcb)).Should().Be(800_000);
        (await _api.WalletAsync(w.Vcb)).Covers(await _api.RowAsync(anchor)).Should().BeTrue("mốc ngân hàng giữ nguyên");
    }

    [Fact]
    public async Task AnExplicitZero_IsAccepted()
    {
        var w = await _api.StartAsync();

        (await AdjustAsync(w, w.Vcb, 0)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(0);
    }

    /// <summary>
    /// Ultrareview PR #55 (F3): điều chỉnh không xoá mốc mà đặt mốc = thời điểm điều chỉnh. Một nháp cũ hơn còn trong Chờ duyệt, xác nhận sau khi điều
    /// chỉnh, không được lấy số ngân hàng cũ của nó đè lên số người dùng vừa đặt.
    /// </summary>
    [Fact]
    public async Task ConfirmingAnOlderDraftAfterAnAdjustment_KeepsTheAdjustedBalance()
    {
        var w = await _api.StartAsync();
        var older = await _api.NotifyAsync(w, 100_000, DateTimeOffset.UtcNow.AddHours(-2), DateTimeOffset.UtcNow.AddHours(-2), 900_000);

        (await AdjustAsync(w, w.Vcb, 750_000)).StatusCode.Should().Be(HttpStatusCode.OK);
        await _api.ConfirmAsync(w, older);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(750_000, "số vừa điều chỉnh đã gồm mọi sự kiện ngân hàng trước nó");
    }

    [Fact]
    public async Task ADraftAfterTheAdjustment_IsAppliedAndAdoptsTheNewBankBalance()
    {
        var w = await _api.StartAsync();
        (await AdjustAsync(w, w.Vcb, 750_000)).StatusCode.Should().Be(HttpStatusCode.OK);
        var later = await _api.NotifyAsync(w, 100_000, DateTimeOffset.UtcNow.AddMinutes(1), DateTimeOffset.UtcNow.AddMinutes(1), 650_000);

        await _api.ConfirmAsync(w, later);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(650_000);
        (await _api.WalletAsync(w.Vcb)).Covers(await _api.RowAsync(later)).Should().BeTrue("thông báo sau điều chỉnh thành mốc mới");
    }

    // ---- Greptile PR #55: giờ ngân hàng chỉ có ngày hoặc chỉ tới phút, so với mốc điều chỉnh (một điểm) ----

    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);

    /// <summary>Điều chỉnh về 750.000 và trả lúc điều chỉnh (mốc của ví); chờ để "lúc nhận" của thông báo sau đó chắc chắn muộn hơn.</summary>
    private async Task<(TransferApi.Wallets W, DateTimeOffset At)> AdjustedAsync()
    {
        var w = await _api.StartAsync();
        (await AdjustAsync(w, w.Vcb, 750_000)).StatusCode.Should().Be(HttpStatusCode.OK);
        var at = (await _api.WalletAsync(w.Vcb)).BankBalanceAsOf!.Value;
        await Task.Delay(1100);
        return (w, at);
    }

    private static DateTimeOffset DateOnlyOf(DateTimeOffset at)
    {
        var vn = at.ToOffset(Vn);
        return new DateTimeOffset(vn.Year, vn.Month, vn.Day, 0, 0, 0, Vn);
    }

    [Fact]
    public async Task A_ADateOnlyNoticeReceivedAfterTheAdjustment_IsApplied_AndAdoptsTheNewBankBalance()
    {
        var (w, at) = await AdjustedAsync();
        var later = await _api.NotifyAsync(w, 100_000, DateOnlyOf(at), DateTimeOffset.UtcNow, 650_000);

        await _api.ConfirmAsync(w, later);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(650_000, "thông báo chỉ ghi ngày, nhận sau điều chỉnh: có thể là sự kiện sau đó");
    }

    [Fact]
    public async Task B_AMinuteOnlyNoticeInTheAdjustmentsMinute_ReceivedAfter_IsApplied()
    {
        var (w, at) = await AdjustedAsync();
        var vn = at.ToOffset(Vn);
        var minute = new DateTimeOffset(vn.Year, vn.Month, vn.Day, vn.Hour, vn.Minute, 0, Vn);
        var later = await _api.NotifyAsync(w, 100_000, minute, DateTimeOffset.UtcNow, 650_000);

        await _api.ConfirmAsync(w, later);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(650_000);
    }

    [Fact]
    public async Task C_ADateOnlyNoticeReceivedBeforeTheAdjustment_IsNotAppliedAgain()
    {
        var (w, at) = await AdjustedAsync();
        var earlier = await _api.NotifyAsync(w, 100_000, DateOnlyOf(at), at.AddMinutes(-1), 900_000);

        await _api.ConfirmAsync(w, earlier);

        (await _api.BalanceAsync(w.Vcb)).Should().Be(750_000, "nhận trước lúc điều chỉnh: số vừa đặt đã gồm nó");
    }
}
