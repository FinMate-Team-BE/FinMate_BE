using FinMate.Application.Admin.Commands;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Categories.Commands;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Categories;

/// <summary>Phase 109 (R6): tắt hoặc ẩn danh mục cha thì các con theo; bật/hiện lại cha thì con giữ nguyên. Cờ tắt = như cũ.</summary>
public class CategoryHierarchyCascadeTests
{
    private readonly Mock<ICategoryRepository> _repository = new();
    private readonly Category _food = new() { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Slug = "food", Kind = Category.KindExpense };
    private readonly Category _coffee;
    private readonly Category _other = new() { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Slug = "fun", Kind = Category.KindExpense };

    public CategoryHierarchyCascadeTests()
    {
        _coffee = new() { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Slug = "coffee", Kind = Category.KindExpense, ParentCategoryId = _food.Id };
        _repository.Setup(r => r.GetByIdAsync(_food.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_food);
        _repository.Setup(r => r.GetSystemListAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync([_food, _coffee, _other]);
    }

    private static ISystemConfigProvider Config(bool hierarchy)
        => Mock.Of<ISystemConfigProvider>(c => c.GetAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = hierarchy } }, null)));

    private SetSystemCategoryActivationCommandHandler Activation(bool hierarchy)
        => new(_repository.Object, Mock.Of<IAuditLogService>(), Mock.Of<IAiCategorySyncService>(), Config(hierarchy));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Deactivating_a_parent_deactivates_its_children_only_when_enabled(bool hierarchy)
    {
        await Activation(hierarchy).HandleAsync(new SetSystemCategoryActivationCommand(Guid.NewGuid(), _food.Id, false, null));

        _food.IsActive.Should().BeFalse();
        _coffee.IsActive.Should().Be(!hierarchy);
        _other.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task Reactivating_a_parent_leaves_children_off()
    {
        _food.IsActive = false;
        _coffee.IsActive = false;

        await Activation(hierarchy: true).HandleAsync(new SetSystemCategoryActivationCommand(Guid.NewGuid(), _food.Id, true, null));

        _food.IsActive.Should().BeTrue();
        _coffee.IsActive.Should().BeFalse();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Hiding_a_parent_hides_its_children_for_that_user_only_when_enabled(bool hierarchy)
    {
        var user = Guid.NewGuid();

        await new SetCategoryHiddenCommandHandler(_repository.Object, Config(hierarchy)).HandleAsync(new SetCategoryHiddenCommand(user, _food.Id, true));

        _repository.Verify(r => r.SetHiddenAsync(user, _food.Id, true, It.IsAny<CancellationToken>()), Times.Once);
        _repository.Verify(r => r.SetHiddenAsync(user, _coffee.Id, true, It.IsAny<CancellationToken>()), hierarchy ? Times.Once() : Times.Never());
        _repository.Verify(r => r.SetHiddenAsync(user, _other.Id, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Showing_a_parent_again_leaves_children_hidden()
    {
        var user = Guid.NewGuid();

        await new SetCategoryHiddenCommandHandler(_repository.Object, Config(true)).HandleAsync(new SetCategoryHiddenCommand(user, _food.Id, false));

        _repository.Verify(r => r.SetHiddenAsync(user, _coffee.Id, It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
