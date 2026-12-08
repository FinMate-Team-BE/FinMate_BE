using FinMate.Infrastructure.Persistence;
using FinMate.Infrastructure.Persistence.Seed;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Phase 109, review PR #64 (P2-2): bộ nạp danh mục con bỏ qua con dưới cha đã là con hoặc đã tắt, và không làm lỗi cả lượt.
/// Lớp này đổi danh mục mặc định trong DB của chính nó (fixture riêng). Mỗi test đưa cây về trạng thái gốc trước, nên kết quả không phụ thuộc thứ tự.
/// </summary>
[Collection("Integration")]
public class CategorySeederTreeTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    /// <summary>Gỡ mọi con đã gieo và trả mọi danh mục hệ thống về cha rỗng, đang bật (trạng thái khi vừa khởi động).</summary>
    private async Task ResetTreeAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        await db.Categories.Where(c => c.ParentCategoryId != null).ExecuteDeleteAsync();
        await db.Categories.Where(c => c.UserId == null)
            .ExecuteUpdateAsync(s => s.SetProperty(c => c.ParentCategoryId, (Guid?)null).SetProperty(c => c.IsActive, true));
    }

    private async Task<int> CountChildrenOfAsync(string parentSlug)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        return await db.Categories.CountAsync(c => c.UserId == null && c.ParentCategoryId != null
            && db.Categories.Any(p => p.Id == c.ParentCategoryId && p.Slug == parentSlug));
    }

    [Fact]
    public async Task Seeder_skips_children_of_a_parent_that_has_become_a_child_P2_2()
    {
        await ResetTreeAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var health = await db.Categories.SingleAsync(c => c.UserId == null && c.Slug == "health");
            var shopping = await db.Categories.SingleAsync(c => c.UserId == null && c.Slug == "shopping");
            health.ParentCategoryId = shopping.Id;
            await db.SaveChangesAsync();
        }

        using (var seedScope = factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var act = () => CategorySeeder.SeedAsync(seedDb, includeChildren: true);

            await act.Should().NotThrowAsync("một cha không hợp lệ không được làm chết cả lượt gieo");
        }

        (await CountChildrenOfAsync("health")).Should().Be(0, "health đã là con của shopping nên không được gieo con dưới nó");
    }

    [Fact]
    public async Task Seeder_skips_children_of_a_deactivated_parent_P2_2()
    {
        await ResetTreeAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var food = await db.Categories.SingleAsync(c => c.UserId == null && c.Slug == "food");
            food.IsActive = false;
            await db.SaveChangesAsync();
        }

        using (var seedScope = factory.Services.CreateScope())
        {
            var seedDb = seedScope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            await CategorySeeder.SeedAsync(seedDb, includeChildren: true);
        }

        (await CountChildrenOfAsync("food")).Should().Be(0, "cha đã tắt thì không gieo con mới dưới nó");
    }
}
