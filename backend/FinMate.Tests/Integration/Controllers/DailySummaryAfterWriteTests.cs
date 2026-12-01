using System.Net;
using System.Net.Http.Json;
using FinMate.API.Controllers;
using FinMate.Application.Common;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.BackgroundJobs;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, G11: <c>DailySummaryJob</c> chỉ chốt HÔM QUA, và báo cáo tháng ưu tiên <c>daily_summaries</c> cho ngày đã chốt. Mọi thao tác
/// thường chạm một ngày đã chốt (xác nhận, sửa, xoá, tạo tay, chuyển ví) phải chốt lại ngày đó, nếu không báo cáo tháng sai mãi.
/// Bất biến chung: sau thao tác, dòng chốt bằng đúng dòng tính lại từ đầu.
/// </summary>
[Collection("Integration")]
public class DailySummaryAfterWriteTests : IClassFixture<AuthApiFactory>
{
    private readonly AuthApiFactory _factory;
    private readonly RefundApi _api;

    public DailySummaryAfterWriteTests(AuthApiFactory factory)
    {
        _factory = factory;
        _api = new RefundApi(factory);
    }

    private record Monthly(long TotalSpentCents, long TotalIncomeCents, int TransactionCount);
    private record BreakdownItem(Guid? CategoryId, long SpentCents);
    private record Breakdown(long TotalSpentCents, List<BreakdownItem> Items);

    /// <summary>Một ngày đã chốt: trưa, hai ngày trước theo giờ Việt Nam.</summary>
    private static DateTimeOffset ClosedDay(int daysAgo = 2)
    {
        var date = VietnamTime.Today().AddDays(-daysAgo);
        return new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(7));
    }

    [Fact]
    public async Task DeletingATransactionOfAClosedDay_RefreshesThatDay()
    {
        var s = await _api.StartAsync();
        var day = ClosedDay();
        var shoes = await _api.SpendAsync(s, 100_000, day);
        await _api.SpendAsync(s, 50_000, day, s.Food, "Phở");
        await CloseAsync(s, day);

        (await _api.SendAsync(HttpMethod.Delete, $"/api/v1/transactions/{shoes.Id}", s.Token)).StatusCode.Should().Be(HttpStatusCode.NoContent);

        (await MonthlyAsync(s, day)).TotalSpentCents.Should().Be(50_000);
        var breakdown = await BreakdownAsync(s, day);
        breakdown.TotalSpentCents.Should().Be(50_000);
        breakdown.Items.Should().ContainSingle().Which.CategoryId.Should().Be(s.Food);
        await ShouldMatchRecomputeAsync(s, day);
    }

    [Fact]
    public async Task ConfirmingADraftOfAClosedDay_RefreshesThatDay()
    {
        var s = await _api.StartAsync();
        var day = ClosedDay();
        var draft = await DraftDebitAsync(s, 70_000, day);
        await CloseAsync(s, day);
        (await MonthlyAsync(s, day)).TotalSpentCents.Should().Be(0, "nháp không được tính");

        (await _api.ConfirmAsync(s, draft)).StatusCode.Should().Be(HttpStatusCode.OK);

        (await MonthlyAsync(s, day)).TotalSpentCents.Should().Be(70_000);
        (await BreakdownAsync(s, day)).TotalSpentCents.Should().Be(70_000);
        await ShouldMatchRecomputeAsync(s, day);
    }

    [Fact]
    public async Task EditingAmountAndMovingTheDate_RefreshesBothDays()
    {
        var s = await _api.StartAsync();
        var (from, to) = (ClosedDay(3), ClosedDay(2));
        var shoes = await _api.SpendAsync(s, 100_000, from);
        await CloseAsync(s, from);
        await CloseAsync(s, to);

        var response = await _api.SendAsync(HttpMethod.Patch, $"/api/v1/transactions/{shoes.Id}", s.Token,
            new UpdateTransactionRequest(s.Account, null, s.Shopping, 80_000, TransactionType.Debit, to, "Shopee - Giày", null));
        response.StatusCode.Should().Be(HttpStatusCode.OK);

        await ShouldMatchRecomputeAsync(s, from);
        await ShouldMatchRecomputeAsync(s, to);
        if (from.Month == to.Month)
        {
            (await MonthlyAsync(s, to)).TotalSpentCents.Should().Be(80_000);
        }
    }

    [Fact]
    public async Task ABackdatedManualEntry_RefreshesThatDay()
    {
        var s = await _api.StartAsync();
        var day = ClosedDay();
        await _api.SpendAsync(s, 10_000, day);
        await CloseAsync(s, day);

        await _api.SpendAsync(s, 40_000, day, merchant: "Ghi bù");

        (await MonthlyAsync(s, day)).TotalSpentCents.Should().Be(50_000);
        await ShouldMatchRecomputeAsync(s, day);
    }

    [Fact]
    public async Task ABackdatedTransfer_LeavesThatDayEqualToARecompute()
    {
        var s = await _api.StartAsync();
        var day = ClosedDay();
        var savings = await _api.CreateAccountAsync(s.Token, "Tiết kiệm", 0);
        await _api.SpendAsync(s, 10_000, day);
        await CloseAsync(s, day);

        var response = await _api.SendAsync(HttpMethod.Post, "/api/v1/transactions/transfer", s.Token,
            new CreateTransferRequest(s.Account, savings, 300_000, day, null));
        response.StatusCode.Should().Be(HttpStatusCode.Created);

        await ShouldMatchRecomputeAsync(s, day);
        (await MonthlyAsync(s, day)).TotalSpentCents.Should().Be(10_000, "chuyển giữa ví của mình không là chi");
    }

    /// <summary>
    /// Ultrareview PR #55 (F4): nhiều thao tác cùng chốt lại một (user, ngày) chưa có dòng chốt, cùng lúc. Upsert kiểu "đọc rồi thêm" cho hai lệnh
    /// INSERT, một lệnh vi phạm unique và làm hỏng transaction của request. Giờ upsert là INSERT … ON CONFLICT và chạy sau khi commit.
    /// </summary>
    [Fact]
    public async Task ConcurrentConfirmationsOfOneClosedDay_AllSucceed_AndTheSummaryIsRight()
    {
        var s = await _api.StartAsync();
        var day = ClosedDay();
        var drafts = new List<Guid>();
        for (var i = 0; i < 6; i++)
        {
            drafts.Add(await DraftDebitAsync(s, 10_000 + i, day.AddMinutes(i)));
        }

        var responses = await Task.WhenAll(drafts.Select(d => _api.ConfirmAsync(s, d)));

        responses.Select(r => r.StatusCode).Should().OnlyContain(c => c == HttpStatusCode.OK);
        (await MonthlyAsync(s, day)).TotalSpentCents.Should().Be(drafts.Count * 10_000 + 15);
        await ShouldMatchRecomputeAsync(s, day);
    }

    private async Task<Guid> UserIdAsync(RefundApi.Session s)
        => await _api.WithDbAsync(db => db.FinancialAccounts.Where(a => a.Id == s.Account).Select(a => a.UserId).SingleAsync());

    /// <summary>Chạy job chốt cho đúng ngày đó, như job đêm đã làm.</summary>
    private async Task CloseAsync(RefundApi.Session s, DateTimeOffset at)
    {
        var userId = await UserIdAsync(s);
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DailySummaryJob>().SummariseUserAsync(userId, VietnamTime.DateOf(at));
    }

    /// <summary>Dòng chốt hiện có phải bằng đúng dòng tính lại từ đầu bây giờ.</summary>
    private async Task ShouldMatchRecomputeAsync(RefundApi.Session s, DateTimeOffset at)
    {
        var userId = await UserIdAsync(s);
        var date = VietnamTime.DateOf(at);
        var stored = await _api.WithDbAsync(db => db.DailySummaries.AsNoTracking().SingleOrDefaultAsync(d => d.UserId == userId && d.SummaryDate == date));
        await CloseAsync(s, at);
        var fresh = await _api.WithDbAsync(db => db.DailySummaries.AsNoTracking().SingleOrDefaultAsync(d => d.UserId == userId && d.SummaryDate == date));

        Snapshot(stored).Should().BeEquivalentTo(Snapshot(fresh), $"dòng chốt ngày {date} phải được chốt lại ngay sau thao tác");
    }

    private static object? Snapshot(DailySummary? d) => d is null ? null : new
    {
        d.TotalSpentCents, d.TotalIncomeCents, d.TotalRefundedCents, d.TransactionCount, d.CashFlowNetCents, d.LoanOutflowCents, d.LoanInflowCents,
        d.GroupFundOutflowCents, d.GroupFundInflowCents, d.ReversalNetCents, d.TopCategoryId, d.TopCategorySpentCents,
    };

    private async Task<Monthly> MonthlyAsync(RefundApi.Session s, DateTimeOffset at)
    {
        var date = VietnamTime.DateOf(at);
        var response = await _api.SendAsync(HttpMethod.Get, $"/api/v1/reports/monthly-summary?year={date.Year}&month={date.Month}", s.Token);
        return (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<Monthly>>(RefundApi.JsonOptions))!.Data;
    }

    private async Task<Breakdown> BreakdownAsync(RefundApi.Session s, DateTimeOffset at)
    {
        var date = VietnamTime.DateOf(at);
        var response = await _api.SendAsync(HttpMethod.Get, $"/api/v1/reports/category-breakdown?year={date.Year}&month={date.Month}", s.Token);
        return (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<Breakdown>>(RefundApi.JsonOptions))!.Data;
    }

    private Task<Guid> DraftDebitAsync(RefundApi.Session s, long amount, DateTimeOffset at)
        => _api.WithDbAsync(async db =>
        {
            var userId = await db.FinancialAccounts.Where(a => a.Id == s.Account).Select(a => a.UserId).SingleAsync();
            var draft = new Transaction
            {
                Id = Guid.NewGuid(), UserId = userId, FinancialAccountId = s.Account, CategoryId = s.Shopping, AmountCents = amount,
                TransactionType = TransactionType.Debit, Source = TransactionSource.Notification, Status = TransactionStatus.Draft,
                MerchantName = "Shopee", TransactedAt = at, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            };
            db.Transactions.Add(draft.WithBankEventKey(db));
            await db.SaveChangesAsync();
            return draft.Id;
        });
}
