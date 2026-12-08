using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Admin.Commands;
using FinMate.Application.Categories;
using FinMate.Application.Categories.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Categories;

/// <summary>
/// Phase 109, review PR #64 (P2-1, R6): danh mục riêng đổi loại hoặc gửi lại cha cũ khi cờ tắt; cascade tắt cha ghi audit cho từng con.
/// </summary>
public class CategoryTreeReviewTests
{
    private readonly Guid _user = Guid.NewGuid();
    private readonly Mock<ICategoryRepository> _repository = new();
    private readonly Category _food = new() { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Name = "Ăn uống", Slug = "food", Kind = Category.KindExpense };
    private readonly Category _coffee;

    public CategoryTreeReviewTests()
    {
        _coffee = new() { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Name = "Cà phê", Slug = "coffee", Kind = Category.KindExpense, ParentCategoryId = _food.Id };
        _repository.Setup(r => r.GetByIdAsync(_food.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_food);
        _repository.Setup(r => r.GetSystemListAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync([_food, _coffee]);
    }

    private static ISystemConfigProvider Config(bool hierarchy)
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = hierarchy } }, null));
        return config.Object;
    }

    private UpdateCategoryCommandHandler Update(bool hierarchy)
        => new(_repository.Object, new UpdateCategoryCommandValidator(), Config(hierarchy));

    /// <summary>Danh mục riêng của người dùng, con của "Ăn uống" (đã tạo khi cờ còn bật).</summary>
    private Category MyChild()
    {
        var mine = new Category { Id = Guid.NewGuid(), UserId = _user, Name = "Con", Slug = "con", Kind = Category.KindExpense, ParentCategoryId = _food.Id };
        _repository.Setup(r => r.GetOwnedByUserAsync(mine.Id, _user, It.IsAny<CancellationToken>())).ReturnsAsync(mine);
        return mine;
    }

    [Fact]
    public async Task Flag_off_changing_the_kind_of_a_child_is_422_not_500_P2_1a()
    {
        var mine = MyChild();

        var act = () => Update(hierarchy: false).HandleAsync(new UpdateCategoryCommand(_user, mine.Id, "Con", null, Kind: Category.KindIncome));

        await act.Should().ThrowAsync<BusinessRuleException>().Where(e => e.ErrorCode == CategoryErrorCodes.ParentKindMismatch);
    }

    [Fact]
    public async Task Flag_off_resending_the_current_parent_is_not_refused_P2_1b()
    {
        var mine = MyChild();

        await Update(hierarchy: false).HandleAsync(new UpdateCategoryCommand(_user, mine.Id, "Con", null, ParentCategoryId: _food.Id));

        mine.ParentCategoryId.Should().Be(_food.Id);
    }

    [Fact]
    public async Task Deactivating_a_parent_writes_an_audit_row_for_each_child_it_switches_off_R6()
    {
        var audit = new Mock<IAuditLogService>();
        var handler = new SetSystemCategoryActivationCommandHandler(_repository.Object, audit.Object, Mock.Of<IAiCategorySyncService>(), Config(true));

        await handler.HandleAsync(new SetSystemCategoryActivationCommand(Guid.NewGuid(), _food.Id, false, null));

        _coffee.IsActive.Should().BeFalse();
        audit.Verify(a => a.LogAsync(
                AuditEvents.AdminCategoryActivationChanged, It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()),
            Times.Exactly(2), "một lần cho cha và một lần cho mỗi con bị tắt theo");
    }

    // Lượt soát thứ hai PR #64 (F5): xoá một con chỉ xếp hàng tính lại cha khi cờ bật; cờ tắt thì con không cộng vào cha nên không có gì để tính.
    private DeleteCategoryCommandHandler Delete(bool hierarchy, Mock<ICategoryBudgetRecomputeTrigger> trigger)
        => new(_repository.Object, Mock.Of<ITransactionRepository>(), trigger.Object, Config(hierarchy));

    [Fact]
    public async Task Flag_off_deleting_a_child_enqueues_no_recompute_F5()
    {
        var mine = MyChild();
        var trigger = new Mock<ICategoryBudgetRecomputeTrigger>();

        await Delete(hierarchy: false, trigger).HandleAsync(new DeleteCategoryCommand(_user, mine.Id));

        trigger.Verify(t => t.Enqueue(It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<Guid?>(), It.IsAny<DateTimeOffset>()), Times.Never);
        mine.ParentCategoryId.Should().BeNull("xoá mềm vẫn gỡ cha dù cờ tắt (P1-2)");
    }

    [Fact]
    public async Task Flag_on_deleting_a_child_enqueues_its_old_parent_for_that_user_F5()
    {
        var mine = MyChild();
        var trigger = new Mock<ICategoryBudgetRecomputeTrigger>();

        await Delete(hierarchy: true, trigger).HandleAsync(new DeleteCategoryCommand(_user, mine.Id));

        trigger.Verify(t => t.Enqueue(
            It.Is<IReadOnlyCollection<Guid>>(ids => ids.Count == 1 && ids.Contains(_food.Id)), _user, It.IsAny<DateTimeOffset>()), Times.Once);
    }
}
