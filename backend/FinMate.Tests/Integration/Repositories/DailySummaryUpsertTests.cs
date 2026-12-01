using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.Persistence;
using FinMate.Infrastructure.Persistence.Repositories;
using FinMate.Tests.Integration.Controllers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace FinMate.Tests.Integration.Repositories;

/// <summary>
/// Ultrareview PR #55 (F4): chốt lại <c>daily_summaries</c> không được làm hỏng thao tác tiền. (1) Hai lần ghi cùng (user, ngày) đua nhau: upsert là
/// INSERT … ON CONFLICT DO UPDATE, không bao giờ ném 23505. (2) Trong một transaction khoá dòng, việc chốt lại được hoãn tới SAU khi commit.
/// </summary>
[Collection("Integration")]
public class DailySummaryUpsertTests : IClassFixture<RefundApiFactory>
{
    private readonly RefundApiFactory _factory;
    private readonly RefundApi _api;

    public DailySummaryUpsertTests(RefundApiFactory factory)
    {
        _factory = factory;
        _api = new RefundApi(factory);
    }

    private static DailySummary Row(Guid user, DateOnly date, long spent) => new()
    {
        Id = Guid.NewGuid(), UserId = user, SummaryDate = date, TotalSpentCents = spent, CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
    };

    private async Task<Guid> UserAsync()
    {
        var s = await _api.StartAsync();
        return await _api.WithDbAsync(db => db.FinancialAccounts.Where(a => a.Id == s.Account).Select(a => a.UserId).SingleAsync());
    }

    [Fact]
    public async Task AnInsertRacingAnUncommittedInsertOfTheSameDay_UpdatesInsteadOfFailing()
    {
        var user = await UserAsync();
        var date = new DateOnly(2026, 11, 1);
        var connectionString = await _api.WithDbAsync(db => Task.FromResult(db.Database.GetConnectionString()!));

        await using var other = new NpgsqlConnection(connectionString);
        await other.OpenAsync();
        await using var tx = await other.BeginTransactionAsync();
        await using (var insert = new NpgsqlCommand(
            "INSERT INTO daily_summaries (id, user_id, summary_date, total_spent_cents, created_at, updated_at) VALUES (@id, @u, @d, 111, now(), now())", other, tx))
        {
            insert.Parameters.AddWithValue("id", Guid.NewGuid());
            insert.Parameters.AddWithValue("u", user);
            insert.Parameters.AddWithValue("d", date);
            await insert.ExecuteNonQueryAsync();
        }

        // Lượt này đọc "chưa có dòng" (bên kia chưa commit), rồi chờ ở unique index tới khi bên kia commit.
        var upsert = _api.WithDbAsync(async db =>
        {
            await new ReportRepository(db).UpsertDailySummaryAsync(Row(user, date, 222));
            return true;
        });
        await Task.Delay(500);
        await tx.CommitAsync();

        (await upsert).Should().BeTrue();
        (await _api.WithDbAsync(db => db.DailySummaries.AsNoTracking().SingleAsync(s => s.UserId == user && s.SummaryDate == date)))
            .TotalSpentCents.Should().Be(222, "lượt sau cập nhật dòng của lượt trước");
    }

    [Fact]
    public async Task InsideARowLockedTransaction_TheRefreshWaitsForTheCommit()
    {
        var s = await _api.StartAsync();
        var user = await _api.WithDbAsync(db => db.FinancialAccounts.Where(a => a.Id == s.Account).Select(a => a.UserId).SingleAsync());
        var day = FinMate.Application.Common.VietnamTime.Today().AddDays(-2);
        var at = new DateTimeOffset(day.ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(7));
        var spent = await _api.SpendAsync(s, 70_000, at);
        // POST /transactions đã tự chốt lại ngày đó (G11); xoá dòng chốt để thấy rõ lúc nào nó được ghi lại.
        await _api.WithDbAsync(db => db.DailySummaries.Where(x => x.UserId == user && x.SummaryDate == day).ExecuteDeleteAsync());

        using var scope = _factory.Services.CreateScope();
        var transactions = scope.ServiceProvider.GetRequiredService<ITransactionRepository>();
        var refresher = scope.ServiceProvider.GetRequiredService<IDailySummaryRefresher>();
        bool? visibleBeforeCommit = null;

        await transactions.RunWithTransactionsLockedAsync(user, [spent.Id], async _ =>
        {
            await refresher.RefreshAsync(user, [day]);
            // Đọc bằng CHÍNH context của transaction: nếu chốt lại chạy ngay thì dòng đã được ghi trong transaction này.
            var context = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            visibleBeforeCommit = await context.DailySummaries.AsNoTracking().AnyAsync(x => x.UserId == user && x.SummaryDate == day);
            return true;
        });

        visibleBeforeCommit.Should().BeFalse("việc chốt lại được hoãn tới sau khi commit");
        (await _api.WithDbAsync(db => db.DailySummaries.AsNoTracking().SingleAsync(x => x.UserId == user && x.SummaryDate == day))).TotalSpentCents
            .Should().Be(70_000);
    }
}
