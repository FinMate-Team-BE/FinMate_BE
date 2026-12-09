using FinMate.Application.Common.Exceptions;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.Persistence;
using FinMate.Tests.Integration.Controllers;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Xunit;

namespace FinMate.Tests.Integration;

/// <summary>
/// Phase 109: trigger <c>trg_categories_hierarchy_guard</c> chặn cây sai ngay ở DB (R1, R2, R7), kể cả khi có đường ghi bỏ qua lớp ứng dụng.
/// Danh mục hệ thống được đặt thẳng vào DB như <see cref="IncomeChildCategory"/>.
/// </summary>
[Collection("Integration")]   // review PR #64: như 161 lớp AuthApiFactory khác; chạy song song sẽ tranh biến DATABASE_URL của host
public class CategoryHierarchyGuardTests(AuthApiFactory factory) : IClassFixture<AuthApiFactory>
{
    private static Category NewSystem(string kind, Guid? parent = null)
    {
        var now = DateTimeOffset.UtcNow;
        return new Category
        {
            Id = Guid.NewGuid(), UserId = null, Name = "Thử cây", Slug = "tree_" + Guid.NewGuid().ToString("N")[..8], Kind = kind,
            ParentCategoryId = parent, IsSystem = true, IsActive = true, CreatedAt = now, UpdatedAt = now,
        };
    }

    /// <summary>Review PR #64 (P2-1): vi phạm trigger đi tới người gọi thành 422 có mã, không còn là DbUpdateException thô.</summary>
    private static async Task ShouldViolate(FinMateDbContext db)
    {
        var act = () => db.SaveChangesAsync();
        await act.Should().ThrowAsync<BusinessRuleException>().Where(e => e.ErrorCode == "CATEGORY_HIERARCHY_INVALID");
    }

    private async Task<(IServiceScope Scope, FinMateDbContext Db, Category Parent)> ParentAsync(string kind = Category.KindExpense)
    {
        var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var parent = NewSystem(kind);
        db.Categories.Add(parent);
        await db.SaveChangesAsync();
        return (scope, db, parent);
    }

    [Fact]
    public async Task Valid_child_of_same_kind_is_accepted()
    {
        var (scope, db, parent) = await ParentAsync();
        using var _ = scope;

        db.Categories.Add(NewSystem(Category.KindExpense, parent.Id));
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task Grandchild_is_rejected()
    {
        var (scope, db, parent) = await ParentAsync();
        using var _ = scope;
        var child = NewSystem(Category.KindExpense, parent.Id);
        db.Categories.Add(child);
        await db.SaveChangesAsync();

        db.Categories.Add(NewSystem(Category.KindExpense, child.Id));
        await ShouldViolate(db);
    }

    [Fact]
    public async Task Child_of_other_kind_is_rejected()
    {
        var (scope, db, parent) = await ParentAsync();
        using var _ = scope;

        db.Categories.Add(NewSystem(Category.KindIncome, parent.Id));
        await ShouldViolate(db);
    }

    [Fact]
    public async Task Loan_cannot_get_children()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var loan = await db.Categories.SingleAsync(c => c.UserId == null && c.Slug == Category.LoanSlug);

        db.Categories.Add(NewSystem(loan.Kind, loan.Id));
        await ShouldViolate(db);
    }

    [Fact]
    public async Task Changing_parent_kind_away_from_children_is_rejected()
    {
        var (scope, db, parent) = await ParentAsync();
        using var _ = scope;
        db.Categories.Add(NewSystem(Category.KindExpense, parent.Id));
        await db.SaveChangesAsync();

        parent.Kind = Category.KindIncome;
        await ShouldViolate(db);
    }
}
