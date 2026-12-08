using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Budgets;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.BackgroundJobs;
using FinMate.Infrastructure.Persistence;
using FinMate.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Phase 109, lượt soát thứ hai của PR #64 (commit dedc179d, c37406dd):
/// F1 khoá cây chỉ khi trigger thật sự kiểm cây; F2 job rebuild kiểm cờ mong đợi; F3 job tính lại theo từng người, xung đột xmin không làm hỏng người khác;
/// F4 cảnh báo của job đổi cha chỉ gửi đúng một lần.
/// </summary>
[Collection("Integration")]
public class CategoryTreeFollowUpTests : IClassFixture<RefundApiFactory>
{
    private const string TreeLock = "SELECT pg_advisory_xact_lock(hashtext('categories_tree'))";

    private readonly RefundApiFactory _factory;
    private readonly RefundApi _api;

    public CategoryTreeFollowUpTests(RefundApiFactory factory)
    {
        _factory = factory;
        _api = new RefundApi(factory);
    }

    private async Task<Category> InsertSystemAsync(Guid? parent = null)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var category = new Category
        {
            Id = Guid.NewGuid(), UserId = null, Name = "Thử cây", Slug = "tree_" + Guid.NewGuid().ToString("N")[..10], Kind = Category.KindExpense,
            ParentCategoryId = parent, IsSystem = true, IsActive = true, CreatedAt = now, UpdatedAt = now,
        };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }

    private Task<Guid> UserIdAsync(RefundApi.Session s)
        => _api.WithDbAsync(db => db.FinancialAccounts.Where(a => a.Id == s.Account).Select(a => a.UserId).SingleAsync());

    /// <summary>Đặt chi của kỳ đang chạy về một số sai có chủ đích, để biết job có tính lại hay không.</summary>
    private Task StaleAsync(Guid budget, long spent)
        => _api.WithDbAsync(db => db.BudgetPeriods.Where(p => p.BudgetId == budget).ExecuteUpdateAsync(p => p.SetProperty(x => x.SpentCents, spent)));

    private static async Task<bool> FinishesWithinAsync(Task task, TimeSpan limit)
        => await Task.WhenAny(task, Task.Delay(limit)) == task;

    // ---------------------------------------------------------------- F1

    [Fact]
    public async Task Renaming_toggling_or_adding_a_top_level_category_does_not_wait_for_the_tree_lock_F1()
    {
        var renamed = await InsertSystemAsync();
        var parent = await InsertSystemAsync();
        var moved = await InsertSystemAsync();

        string connectionString;
        using (var scope = _factory.Services.CreateScope())
        {
            connectionString = scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Database.GetConnectionString()!;
        }

        // Một giao dịch khác đang giữ khoá cây (như một lần đổi cha chưa commit).
        await using var holder = new NpgsqlConnection(connectionString);
        await holder.OpenAsync();
        var holding = await holder.BeginTransactionAsync();
        await using (var take = new NpgsqlCommand(TreeLock, holder, holding))
        {
            await take.ExecuteNonQueryAsync();
        }

        using var renameScope = _factory.Services.CreateScope();
        using var moveScope = _factory.Services.CreateScope();
        Task move = Task.CompletedTask;
        try
        {
            // Đổi tên + bật/tắt đi qua repository thật: Categories.Update() đưa MỌI cột vào SET, kể cả parent_category_id và kind (không đổi giá trị).
            var renameDb = renameScope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var tracked = await renameDb.Categories.SingleAsync(c => c.Id == renamed.Id);
            tracked.Name = "Đổi tên";
            tracked.IsActive = false;
            (await FinishesWithinAsync(new CategoryRepository(renameDb).UpdateAsync(tracked), TimeSpan.FromSeconds(3)))
                .Should().BeTrue("đổi tên và bật/tắt không kiểm cây, nên không được chờ khoá cây");

            (await FinishesWithinAsync(InsertSystemAsync(), TimeSpan.FromSeconds(3)))
                .Should().BeTrue("thêm danh mục không có cha không kiểm cây");

            // Đối chứng: đổi cha THẬT SỰ phải chờ, chứng tỏ khoá đang được giữ.
            var moveDb = moveScope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var child = await moveDb.Categories.SingleAsync(c => c.Id == moved.Id);
            child.ParentCategoryId = parent.Id;
            move = moveDb.SaveChangesAsync();
            (await FinishesWithinAsync(move, TimeSpan.FromSeconds(1))).Should().BeFalse("đổi cha phải lấy khoá cây");
        }
        finally
        {
            await holding.RollbackAsync();
        }

        await move;   // khoá nhả: lần đổi cha đi tiếp và thành công
        (await _api.WithDbAsync(db => db.Categories.Where(c => c.Id == moved.Id).Select(c => c.ParentCategoryId).SingleAsync()))
            .Should().Be(parent.Id);
    }

    // ---------------------------------------------------------------- F2

    private static Mock<ISystemConfigProvider> ConfigSaying(params bool[] values)
    {
        var config = new Mock<ISystemConfigProvider>();
        var sequence = config.SetupSequence(c => c.GetAsync(It.IsAny<CancellationToken>()));
        foreach (var value in values)
        {
            sequence = sequence.ReturnsAsync(new SystemConfigSnapshot(
                0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = value } }, null));
        }

        return config;
    }

    /// <summary>Người dùng có ngân sách ở cha P; P có con C; chi ở cả hai. Kỳ đang chạy bị đặt về 999.</summary>
    private async Task<(Guid Budget, long Expected)> ParentWithChildAndStalePeriodAsync()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var s = await _api.StartAsync();
        var parent = await InsertSystemAsync();
        var child = await InsertSystemAsync(parent.Id);
        var budget = await _api.BudgetAsync(s, 3_000_000, category: parent.Id);
        await _api.SpendAsync(s, 1_000_000, category: parent.Id);
        await _api.SpendAsync(s, 500_000, category: child.Id);
        await StaleAsync(budget, 999);
        return (budget, 1_500_000);
    }

    private CategoryHierarchyRebuildJob RebuildJob(IServiceScope scope, ISystemConfigProvider config, ILogger<CategoryHierarchyRebuildJob>? logger = null)
        => new(scope.ServiceProvider.GetRequiredService<FinMateDbContext>(), scope.ServiceProvider.GetRequiredService<CategoryBudgetRecomputeJob>(),
            config, logger ?? NullLogger<CategoryHierarchyRebuildJob>.Instance);

    /// <summary>Ghi lại mức và câu log đã định dạng, để kiểm job nói gì khi bỏ qua.</summary>
    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    [Fact]
    public async Task A_rebuild_that_still_reads_another_flag_after_invalidating_is_skipped_F2()
    {
        // Chủ dự án chốt (2026-12-08): cờ đã bị đổi thêm lần nữa (hoặc máy chạy job còn bản cũ) thì job này BỎ QUA, không ném lỗi.
        // Job của lần đổi sau mang đúng giá trị và làm việc đó; ném lỗi chỉ làm Hangfire thử lại vô ích rồi đánh dấu thất bại.
        var (budget, _) = await ParentWithChildAndStalePeriodAsync();
        var stale = ConfigSaying(false, false, false);   // bộ nhớ đệm (hoặc máy khác) vẫn nói cờ tắt
        var logger = new RecordingLogger<CategoryHierarchyRebuildJob>();

        using (var scope = _factory.Services.CreateScope())
        {
            var act = () => RebuildJob(scope, stale.Object, logger).RunAsync(expectedEnabled: true);
            await act.Should().NotThrowAsync("bỏ qua là kết thúc bình thường, Hangfire không thử lại");
        }

        stale.Verify(c => c.Invalidate(), Times.Once);
        (await _api.PeriodAsync(budget)).SpentCents.Should().Be(999, "không được tính lại theo cờ cũ");
        logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Information && e.Message.Contains("skipped"))
            .Which.Message.Should().Contain("expected categoryHierarchy=True").And.Contain("current=False");
    }

    [Fact]
    public async Task A_rebuild_that_reads_the_new_flag_after_invalidating_recomputes_F2()
    {
        var (budget, expected) = await ParentWithChildAndStalePeriodAsync();
        var config = ConfigSaying(false, true);   // lần đầu còn cũ, đọc lại sau Invalidate thì đúng

        using (var scope = _factory.Services.CreateScope())
        {
            await RebuildJob(scope, config.Object).RunAsync(expectedEnabled: true);
        }

        config.Verify(c => c.Invalidate(), Times.Once);
        (await _api.PeriodAsync(budget)).SpentCents.Should().Be(expected);
    }

    // ---------------------------------------------------------------- F3

    /// <summary>
    /// Gọi service thật rồi, với người bị chọn, sửa kỳ của họ từ một kết nối khác (đổi xmin): lần lưu của job gặp xung đột lạc quan.
    /// <paramref name="conflicts"/> = số lần gây xung đột (int.MaxValue = mãi mãi).
    /// </summary>
    private sealed class ConflictingPeriods(IBudgetPeriodService inner, IServiceProvider services, Guid victim, Guid victimBudget, int conflicts)
        : IBudgetPeriodService
    {
        public int VictimCalls { get; private set; }

        public Task<IReadOnlyList<BudgetAlert>> ApplyDeltaAsync(Guid userId, Guid? categoryId, long spentDeltaCents, DateTimeOffset transactedAt, CancellationToken ct = default)
            => inner.ApplyDeltaAsync(userId, categoryId, spentDeltaCents, transactedAt, ct);

        public async Task<IReadOnlyList<BudgetAlert>> RecomputeAsync(
            Guid userId, IReadOnlyCollection<Transaction> pending, IReadOnlyCollection<(Guid? CategoryId, DateTimeOffset At)> touched, CancellationToken ct = default)
        {
            var alerts = await inner.RecomputeAsync(userId, pending, touched, ct);
            if (userId == victim && VictimCalls++ < conflicts)
            {
                using var scope = services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().BudgetPeriods
                    .Where(p => p.BudgetId == victimBudget)
                    .ExecuteUpdateAsync(p => p.SetProperty(x => x.SpentCents, x => x.SpentCents), ct);
            }

            return alerts;
        }
    }

    private async Task<(Guid Parent, Guid Victim, Guid VictimBudget, Guid OtherBudget)> TwoOwnersWithStalePeriodsAsync()
    {
        var parent = await InsertSystemAsync();
        var victim = await _api.StartAsync();
        var other = await _api.StartAsync();
        var victimBudget = await _api.BudgetAsync(victim, 3_000_000, category: parent.Id);
        var otherBudget = await _api.BudgetAsync(other, 3_000_000, category: parent.Id);
        await _api.SpendAsync(victim, 400_000, category: parent.Id);
        await _api.SpendAsync(other, 400_000, category: parent.Id);
        await StaleAsync(victimBudget, 999);
        await StaleAsync(otherBudget, 999);
        return (parent.Id, await UserIdAsync(victim), victimBudget, otherBudget);
    }

    private static CategoryBudgetRecomputeJob RecomputeJob(IServiceScope scope, IBudgetPeriodService periods)
        => new(scope.ServiceProvider.GetRequiredService<FinMateDbContext>(), periods,
            scope.ServiceProvider.GetRequiredService<FinMate.Application.Groups.IGroupLedger>(),
            scope.ServiceProvider.GetRequiredService<IBudgetAlertNotifier>());

    [Fact]
    public async Task A_one_off_xmin_conflict_is_retried_for_that_owner_and_everyone_is_recomputed_F3()
    {
        var (parent, victim, victimBudget, otherBudget) = await TwoOwnersWithStalePeriodsAsync();

        using (var scope = _factory.Services.CreateScope())
        {
            var periods = new ConflictingPeriods(scope.ServiceProvider.GetRequiredService<IBudgetPeriodService>(), _factory.Services, victim, victimBudget, conflicts: 1);
            await RecomputeJob(scope, periods).RunAsync([parent], null, DateTimeOffset.UtcNow);
            periods.VictimCalls.Should().Be(2, "người gặp xung đột được thử lại");
        }

        (await _api.PeriodAsync(victimBudget)).SpentCents.Should().Be(400_000);
        (await _api.PeriodAsync(otherBudget)).SpentCents.Should().Be(400_000);
    }

    [Fact]
    public async Task An_owner_that_keeps_conflicting_does_not_stop_the_others_F3()
    {
        var (parent, victim, victimBudget, otherBudget) = await TwoOwnersWithStalePeriodsAsync();

        using (var scope = _factory.Services.CreateScope())
        {
            var periods = new ConflictingPeriods(scope.ServiceProvider.GetRequiredService<IBudgetPeriodService>(), _factory.Services, victim, victimBudget, conflicts: int.MaxValue);
            var act = () => RecomputeJob(scope, periods).RunAsync([parent], null, DateTimeOffset.UtcNow);

            await act.Should().ThrowAsync<InvalidOperationException>("còn người chưa tính lại được: Hangfire thử lại cả job (tính lại, không cộng dồn)");
            periods.VictimCalls.Should().Be(CategoryBudgetRecomputeJob.MaxAttemptsPerOwner);
        }

        (await _api.PeriodAsync(otherBudget)).SpentCents.Should().Be(400_000, "người khác vẫn được tính lại và lưu");
        (await _api.PeriodAsync(victimBudget)).SpentCents.Should().Be(999);
    }

    // ---------------------------------------------------------------- F4

    [Fact]
    public async Task Running_the_job_twice_then_the_alert_sweep_pushes_the_parent_alert_exactly_once_F4()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var s = await _api.StartAsync();
        var coffee = await InsertSystemAsync();
        await _api.BudgetAsync(s, 3_000_000, category: s.Food);
        await _api.SpendAsync(s, 1_800_000, category: s.Food);
        await _api.SpendAsync(s, 1_000_000, category: coffee.Id);
        await _api.WithDbAsync(db => db.Categories.Where(c => c.Id == coffee.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.ParentCategoryId, s.Food)));
        var userId = await UserIdAsync(s);

        for (var run = 0; run < 2; run++)
        {
            using var scope = _factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<CategoryBudgetRecomputeJob>().RunAsync([s.Food], userId, DateTimeOffset.UtcNow);
        }

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<BudgetAlertJob>().RunAsync();
        }

        _factory.Push.Sent.Count(x => x.UserId == userId && x.Body.Contains("hạn mức Ăn uống")).Should().Be(1);
    }
}
