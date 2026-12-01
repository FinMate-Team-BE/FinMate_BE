using System.Net;
using FinMate.Application.Common;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, G10: chi tiêu của kỳ ngân sách là chi RÒNG chặn dưới ở 0 (BR-RF-06). Một khoản hoàn tháng này cho món mua tháng trước làm kỳ này
/// tính lại thành max(0, −200.000) = 0; trước đây khoản chi thường sau đó cộng delta từ 0 nên kỳ thành 100.000 thay vì max(0, 100.000 − 200.000) = 0.
/// </summary>
[Collection("Integration")]
public class BudgetNetAfterRefundTests : IClassFixture<AuthApiFactory>
{
    private readonly RefundApi _api;

    public BudgetNetAfterRefundTests(AuthApiFactory factory)
    {
        _api = new RefundApi(factory);
    }

    [Fact]
    public async Task SpendingAfterACrossMonthRefund_FollowsTheNetRule()
    {
        var s = await _api.StartAsync();
        var budget = await _api.BudgetAsync(s, 1_000_000, s.Shopping);
        var lastMonth = new DateTimeOffset(VietnamTime.Today().AddDays(1 - VietnamTime.Today().Day).AddDays(-5).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(7));
        var shoes = await _api.SpendAsync(s, 200_000, lastMonth);
        (await _api.RefundAsync(s, shoes.Id, new { amountCents = 200_000, transactedAt = DateTimeOffset.UtcNow })).StatusCode.Should().Be(HttpStatusCode.Created);
        (await _api.PeriodAsync(budget)).SpentCents.Should().Be(0);

        await _api.SpendAsync(s, 100_000);
        (await _api.PeriodAsync(budget)).SpentCents.Should().Be(0, "max(0, 100.000 − 200.000)");

        var more = await _api.SpendAsync(s, 150_000);
        (await _api.PeriodAsync(budget)).SpentCents.Should().Be(50_000, "max(0, 250.000 − 200.000)");

        (await _api.SendAsync(HttpMethod.Delete, $"/api/v1/transactions/{more.Id}", s.Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);
        (await _api.PeriodAsync(budget)).SpentCents.Should().Be(0);
    }

    /// <summary>Greptile PR #55 (cùng gốc G10): ngân sách tạo giữa tháng bắt đầu từ chi ròng của tháng, không phải từ số đã chặn ở 0.</summary>
    [Fact]
    public async Task ABudgetCreatedAfterACrossMonthRefund_StartsFromTheNet()
    {
        var s = await _api.StartAsync();
        var lastMonth = new DateTimeOffset(VietnamTime.Today().AddDays(1 - VietnamTime.Today().Day).AddDays(-5).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(7));
        var shoes = await _api.SpendAsync(s, 200_000, lastMonth);
        (await _api.RefundAsync(s, shoes.Id, new { amountCents = 200_000, transactedAt = DateTimeOffset.UtcNow })).StatusCode.Should().Be(HttpStatusCode.Created);

        var budget = await _api.BudgetAsync(s, 1_000_000, s.Shopping);
        await _api.SpendAsync(s, 100_000);

        (await _api.PeriodAsync(budget)).SpentCents.Should().Be(0, "max(0, 100.000 − 200.000)");
    }
}
