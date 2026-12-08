using System.Net;
using System.Net.Http.Json;
using FinMate.Application.Common.Exceptions;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.BackgroundJobs;
using FinMate.Infrastructure.Persistence;
using FinMate.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Phase 109, review PR #64: P1-1 (job đổi cha gửi cảnh báo), P1-2 (đang có con của mọi loại chặn đổi cha), P2-1 (lỗi trigger thành 422),
/// P2-6 (báo cáo gom cha trừ hoàn tiền của con), P2-8 (khoá chung cho sửa cây danh mục). Mỗi test tự dựng danh mục riêng của nó.
/// </summary>
[Collection("Integration")]
public class CategoryTreeReviewTests : IClassFixture<RefundApiFactory>
{
    private readonly RefundApiFactory _factory;
    private readonly RefundApi _api;

    public CategoryTreeReviewTests(RefundApiFactory factory)
    {
        _factory = factory;
        _api = new RefundApi(factory);
    }

    private sealed record TokenData(string AccessToken);
    private sealed record Breakdown(long TotalSpentCents, List<BreakdownItem> Items);
    private sealed record BreakdownItem(Guid? CategoryId, long SpentCents);

    /// <summary>Danh mục hệ thống (không thuộc user) do test dựng; slug duy nhất để nhiều test không đụng nhau.</summary>
    private async Task<Category> InsertSystemAsync(Guid? parent = null, string kind = Category.KindExpense)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var category = new Category
        {
            Id = Guid.NewGuid(), UserId = null, Name = "Thử cây", Slug = "tree_" + Guid.NewGuid().ToString("N")[..10], Kind = kind,
            ParentCategoryId = parent, IsSystem = true, IsActive = true, CreatedAt = now, UpdatedAt = now,
        };
        db.Categories.Add(category);
        await db.SaveChangesAsync();
        return category;
    }

    private async Task<string> AdminTokenAsync()
    {
        var response = await _api.Client.PostAsJsonAsync("/api/v1/auth/login", new { email = AuthApiFactory.AdminEmail, password = AuthApiFactory.AdminPassword });
        return (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<TokenData>>(RefundApi.JsonOptions))!.Data.AccessToken;
    }

    private async Task<Guid> CreateChildAsync(RefundApi.Session s, Guid parent)
    {
        var response = await _api.SendAsync(HttpMethod.Post, "/api/v1/categories", s.Token, new { name = "Con riêng", parentCategoryId = parent });
        response.IsSuccessStatusCode.Should().BeTrue();
        return (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<RefundApi.IdData>>(RefundApi.JsonOptions))!.Data.Id;
    }

    private Task<Guid> UserIdAsync(RefundApi.Session s)
        => _api.WithDbAsync(db => db.FinancialAccounts.Where(a => a.Id == s.Account).Select(a => a.UserId).SingleAsync());

    [Fact]
    public async Task Admin_cannot_move_a_system_parent_that_has_a_user_child_P1_2()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var s = await _api.StartAsync();
        var parent = await InsertSystemAsync();
        var other = await InsertSystemAsync();
        await CreateChildAsync(s, parent.Id);

        var response = await _api.SendAsync(HttpMethod.Patch, $"/api/v1/admin/categories/{parent.Id}", await AdminTokenAsync(), new { parentCategoryId = other.Id });

        response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
    }

    [Fact]
    public async Task Once_the_user_deletes_that_child_the_admin_can_move_the_parent_P1_2()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var s = await _api.StartAsync();
        var parent = await InsertSystemAsync();
        var other = await InsertSystemAsync();
        var child = await CreateChildAsync(s, parent.Id);

        var deleted = await _api.SendAsync(HttpMethod.Delete, $"/api/v1/categories/{child}", s.Token);
        deleted.IsSuccessStatusCode.Should().BeTrue();
        (await _api.WithDbAsync(db => db.Categories.IgnoreQueryFilters().Where(c => c.Id == child).Select(c => c.ParentCategoryId).SingleAsync()))
            .Should().BeNull("xoá mềm danh mục thì gỡ cha");

        var response = await _api.SendAsync(HttpMethod.Patch, $"/api/v1/admin/categories/{parent.Id}", await AdminTokenAsync(), new { parentCategoryId = other.Id });

        response.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task A_trigger_violation_reaches_the_caller_as_422_not_500_P2_1()
    {
        var parent = await InsertSystemAsync();
        var child = await InsertSystemAsync(parent.Id);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var tracked = await db.Categories.SingleAsync(c => c.Id == child.Id);
        tracked.Kind = Category.KindIncome;   // con khác loại với cha: trigger R2 chặn, lớp ứng dụng không chạy ở đường này

        var act = () => new CategoryRepository(db).UpdateAsync(tracked);

        await act.Should().ThrowAsync<BusinessRuleException>().Where(e => e.ErrorCode == "CATEGORY_HIERARCHY_INVALID");
    }

    [Fact]
    public async Task Two_parent_changes_racing_cannot_build_a_three_level_tree_P2_8()
    {
        // X dưới P (A) và P dưới Q (B) chạy song song: đúng một bên được đi tiếp; cây không được có ba cấp.
        var x = await InsertSystemAsync();
        var p = await InsertSystemAsync();
        var q = await InsertSystemAsync();
        using var scopeA = _factory.Services.CreateScope();
        using var scopeB = _factory.Services.CreateScope();
        var dbA = scopeA.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var dbB = scopeB.ServiceProvider.GetRequiredService<FinMateDbContext>();

        await using var txA = await dbA.Database.BeginTransactionAsync();
        var childA = await dbA.Categories.SingleAsync(c => c.Id == x.Id);
        childA.ParentCategoryId = p.Id;
        await dbA.SaveChangesAsync();

        await using var txB = await dbB.Database.BeginTransactionAsync();
        var parentB = await dbB.Categories.SingleAsync(c => c.Id == p.Id);
        parentB.ParentCategoryId = q.Id;
        var pending = dbB.SaveChangesAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(500));   // B đã chạy hết trigger của nó nếu không bị khoá

        await txA.CommitAsync();

        Func<Task> waitB = () => pending;
        await waitB.Should().ThrowAsync<BusinessRuleException>("B phải chờ A xong rồi bị từ chối (cây đã có X dưới P)");
        (await dbA.Categories.AsNoTracking().Where(c => c.Id == p.Id).Select(c => c.ParentCategoryId).SingleAsync())
            .Should().BeNull("P không được thành con khi đã có con");
    }

    [Fact]
    public async Task Grouped_breakdown_nets_a_child_refund_into_its_parent_P2_6()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var s = await _api.StartAsync();
        var coffee = await InsertSystemAsync(s.Food);
        var lastMonth = DateTimeOffset.UtcNow.AddMonths(-1);

        await _api.SpendAsync(s, 500_000, category: s.Food);
        var january = await _api.SpendAsync(s, 300_000, at: lastMonth, category: coffee.Id);
        // Hoàn món mua kỳ trước: danh mục con có chi ròng ÂM trong tháng này và phải trừ vào cha.
        (await _api.RefundAsync(s, january.Id)).IsSuccessStatusCode.Should().BeTrue();

        var response = await _api.SendAsync(HttpMethod.Get, "/api/v1/reports/category-breakdown?groupByParent=true", s.Token);
        var breakdown = (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<Breakdown>>(RefundApi.JsonOptions))!.Data;

        breakdown.Items.Should().ContainSingle(i => i.CategoryId == s.Food).Which.SpentCents.Should().Be(200_000);
        breakdown.TotalSpentCents.Should().Be(200_000);
    }

    [Fact]
    public async Task Moving_a_child_recomputes_the_parent_budget_and_pushes_its_alert_P1_1()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var s = await _api.StartAsync();
        var coffee = await InsertSystemAsync();
        var budget = await _api.BudgetAsync(s, 3_000_000, category: s.Food);
        await _api.SpendAsync(s, 1_800_000, category: s.Food);   // 60%: chưa có cảnh báo
        await _api.SpendAsync(s, 1_000_000, category: coffee.Id);   // Cà phê chưa là con nên không vào ngân sách Ăn uống

        await _api.WithDbAsync(async db =>
        {
            await db.Categories.Where(c => c.Id == coffee.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.ParentCategoryId, s.Food));
            return 0;
        });

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CategoryBudgetRecomputeJob>().RunAsync([s.Food], null, DateTimeOffset.UtcNow);
        }

        var period = await _api.PeriodAsync(budget);
        period.SpentCents.Should().Be(2_800_000);
        period.AlertT2SentAt.Should().NotBeNull("93% vượt mốc 90%");
        var userId = await UserIdAsync(s);
        // Cảnh báo ngân sách nói "...hạn mức Ăn uống..."; push khác của giao dịch không có câu này.
        _factory.Push.Sent.Should().Contain(x => x.UserId == userId && x.Body.Contains("hạn mức Ăn uống"),
            "cảnh báo phải được gửi, không chỉ đánh dấu");
    }

    [Fact]
    public async Task The_job_recomputes_the_month_the_change_was_made_in_not_the_month_it_runs_P2_7()
    {
        // Đổi cha lúc 23:59 ngày 31/01 (giờ VN), job chạy 00:01 ngày 01/02: kỳ THÁNG 1 phải được tính lại, không phải kỳ tháng chạy job.
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var s = await _api.StartAsync();
        var coffee = await InsertSystemAsync();
        var budget = await _api.BudgetAsync(s, 3_000_000, category: s.Food);
        var january15 = new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.FromHours(7));
        await _api.SpendAsync(s, 800_000, at: january15, category: s.Food);
        await _api.SpendAsync(s, 400_000, at: january15.AddDays(5), category: coffee.Id);   // chưa là con: chưa vào ngân sách Ăn uống
        await _api.WithDbAsync(async db =>
        {
            await db.Categories.Where(c => c.Id == coffee.Id).ExecuteUpdateAsync(c => c.SetProperty(x => x.ParentCategoryId, s.Food));
            return 0;
        });
        var enqueuedAt = new DateTimeOffset(2026, 1, 31, 23, 59, 0, TimeSpan.FromHours(7));

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CategoryBudgetRecomputeJob>().RunAsync([s.Food], null, enqueuedAt);
        }

        var january = await _api.PeriodAsync(budget, january15);
        january.SpentCents.Should().Be(1_200_000, "tháng 1 phải gồm cà phê sau khi đổi cha");
    }

    [Fact]
    public async Task A_user_category_move_recomputes_only_that_users_budgets_P2_7()
    {
        await _factory.SetFeaturesAsync(categoryHierarchy: true);
        var mine = await _api.StartAsync();
        var other = await _api.StartAsync();
        var budgetMine = await _api.BudgetAsync(mine, 3_000_000, category: mine.Food);
        var budgetOther = await _api.BudgetAsync(other, 3_000_000, category: other.Food);
        await _api.SpendAsync(mine, 500_000, category: mine.Food);
        await _api.SpendAsync(other, 500_000, category: other.Food);
        var userCategory = await CreateUserCategoryAsync(mine);
        await _api.SpendAsync(mine, 200_000, category: userCategory);
        await _api.WithDbAsync(async db =>
        {
            // Ngân sách của người kia bị đặt sai có chủ đích: nếu job tính lại nhầm người, con số này sẽ đổi.
            await db.BudgetPeriods.Where(p => p.BudgetId == budgetOther).ExecuteUpdateAsync(p => p.SetProperty(x => x.SpentCents, 999));
            await db.Categories.Where(c => c.Id == userCategory).ExecuteUpdateAsync(c => c.SetProperty(x => x.ParentCategoryId, mine.Food));
            return 0;
        });
        var ownerId = await UserIdAsync(mine);

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<CategoryBudgetRecomputeJob>().RunAsync([mine.Food], ownerId, DateTimeOffset.UtcNow);
        }

        (await _api.PeriodAsync(budgetMine)).SpentCents.Should().Be(700_000);
        (await _api.PeriodAsync(budgetOther)).SpentCents.Should().Be(999, "danh mục riêng của người này chỉ đổi cha của người này");
    }

    /// <summary>Danh mục riêng của chính người dùng, chưa có cha (cha được gán sau bằng DB để test kiểm soát đúng lúc đổi).</summary>
    private async Task<Guid> CreateUserCategoryAsync(RefundApi.Session s)
    {
        var response = await _api.SendAsync(HttpMethod.Post, "/api/v1/categories", s.Token, new { name = "Riêng " + Guid.NewGuid().ToString("N")[..6] });
        response.IsSuccessStatusCode.Should().BeTrue();
        return (await response.Content.ReadFromJsonAsync<RefundApi.Envelope<RefundApi.IdData>>(RefundApi.JsonOptions))!.Data.Id;
    }
}
