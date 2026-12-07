using FinMate.Domain.Entities;
using FinMate.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Tests.Integration;

/// <summary>
/// Phase 108: một danh mục con hệ thống dưới "Thu nhập" (Kind = income, slug khác "income"), đặt thẳng vào DB vì seeder để danh mục con sau cờ
/// <c>features.categoryHierarchy</c> (tắt). Dùng để kiểm mọi chỗ nhận diện thu nhập đọc Kind chứ không so slug.
/// </summary>
internal static class IncomeChildCategory
{
    public static async Task<Guid> InsertAsync(FinMateDbContext db)
    {
        var income = await db.Categories.SingleAsync(c => c.UserId == null && c.Slug == "income");
        var now = DateTimeOffset.UtcNow;
        var child = new Category
        {
            Id = Guid.NewGuid(),
            UserId = null,
            Name = "Tiền lương",
            Slug = "income_t" + Guid.NewGuid().ToString("N")[..8],
            IconName = "payments",
            Kind = Category.KindIncome,
            ParentCategoryId = income.Id,
            IsSystem = true,
            IsActive = true,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.Categories.Add(child);
        await db.SaveChangesAsync();
        return child.Id;
    }
}
