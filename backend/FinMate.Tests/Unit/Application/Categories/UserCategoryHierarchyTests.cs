using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Categories.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Categories;

/// <summary>
/// Phase 109 (R1, R2, R5, R7; lỗi P2-5): danh mục riêng chỉ làm con của danh mục hệ thống cùng loại, đang dùng, chưa là con, không phải
/// "Cho vay / Mượn"; cờ <c>features.categoryHierarchy</c> tắt thì không đặt được cha (bỏ cha vẫn được).
/// </summary>
public class UserCategoryHierarchyTests
{
    private readonly Guid _user = Guid.NewGuid();
    private readonly Mock<ICategoryRepository> _repository = new();
    private readonly Category _food = new() { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Name = "Ăn uống", Slug = "food", Kind = Category.KindExpense };

    public UserCategoryHierarchyTests()
        => _repository.Setup(r => r.GetByIdAsync(_food.Id, It.IsAny<CancellationToken>())).ReturnsAsync(_food);

    private static ISystemConfigProvider Config(bool hierarchy)
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = hierarchy } }, null));
        return config.Object;
    }

    private CreateCategoryCommandHandler Create(bool hierarchy = true)
        => new(_repository.Object, new CreateCategoryCommandValidator(), Config(hierarchy));

    private UpdateCategoryCommandHandler Update(bool hierarchy = true)
        => new(_repository.Object, new UpdateCategoryCommandValidator(), Config(hierarchy));

    private async Task Rejected(Func<Task> act, string code)
        => await act.Should().ThrowAsync<BusinessRuleException>().Where(e => e.ErrorCode == code);

    [Fact]
    public async Task Flag_off_setting_a_parent_is_422_P2_5()
        => await Rejected(() => Create(hierarchy: false).HandleAsync(new CreateCategoryCommand(_user, "Con", null, ParentCategoryId: _food.Id)),
            CategoryErrorCodes.HierarchyDisabled);

    [Fact]
    public async Task Flag_off_clearing_a_parent_still_works()
    {
        var mine = new Category { Id = Guid.NewGuid(), UserId = _user, Name = "Con", Slug = "con", ParentCategoryId = _food.Id };
        _repository.Setup(r => r.GetOwnedByUserAsync(mine.Id, _user, It.IsAny<CancellationToken>())).ReturnsAsync(mine);

        await Update(hierarchy: false).HandleAsync(new UpdateCategoryCommand(_user, mine.Id, "Con", null, ParentCategoryId: Guid.Empty));

        mine.ParentCategoryId.Should().BeNull();
    }

    [Fact]
    public async Task Child_without_kind_takes_parent_kind()
    {
        Category? saved = null;
        _repository.Setup(r => r.AddAsync(It.IsAny<Category>(), It.IsAny<CancellationToken>())).Callback<Category, CancellationToken>((c, _) => saved = c);
        var income = new Category { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Name = "Thu nhập", Slug = "income", Kind = Category.KindIncome };
        _repository.Setup(r => r.GetByIdAsync(income.Id, It.IsAny<CancellationToken>())).ReturnsAsync(income);

        await Create().HandleAsync(new CreateCategoryCommand(_user, "Thưởng dự án", null, ParentCategoryId: income.Id));

        saved!.Kind.Should().Be(Category.KindIncome);
    }

    [Fact]
    public async Task Child_of_other_kind_is_rejected()
        => await Rejected(() => Create().HandleAsync(new CreateCategoryCommand(_user, "Con", null, Kind: Category.KindIncome, ParentCategoryId: _food.Id)),
            CategoryErrorCodes.ParentKindMismatch);

    [Fact]
    public async Task Changing_kind_of_a_child_away_from_parent_kind_is_rejected()
    {
        var mine = new Category { Id = Guid.NewGuid(), UserId = _user, Name = "Con", Slug = "con", Kind = Category.KindExpense, ParentCategoryId = _food.Id };
        _repository.Setup(r => r.GetOwnedByUserAsync(mine.Id, _user, It.IsAny<CancellationToken>())).ReturnsAsync(mine);

        await Rejected(() => Update().HandleAsync(new UpdateCategoryCommand(_user, mine.Id, "Con", null, Kind: Category.KindIncome)),
            CategoryErrorCodes.ParentKindMismatch);
    }

    [Fact]
    public async Task Parent_that_is_already_a_child_is_rejected()
    {
        var coffee = new Category { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Name = "Cà phê", Slug = "coffee", Kind = Category.KindExpense, ParentCategoryId = _food.Id };
        _repository.Setup(r => r.GetByIdAsync(coffee.Id, It.IsAny<CancellationToken>())).ReturnsAsync(coffee);

        await Rejected(() => Create().HandleAsync(new CreateCategoryCommand(_user, "Con", null, ParentCategoryId: coffee.Id)), CategoryErrorCodes.ParentHasParent);
    }

    [Fact]
    public async Task Loan_cannot_be_a_parent()
    {
        var loan = new Category { Id = Guid.NewGuid(), IsSystem = true, IsActive = true, Name = "Cho vay", Slug = Category.LoanSlug, Kind = Category.KindExpense };
        _repository.Setup(r => r.GetByIdAsync(loan.Id, It.IsAny<CancellationToken>())).ReturnsAsync(loan);

        await Rejected(() => Create().HandleAsync(new CreateCategoryCommand(_user, "Con", null, ParentCategoryId: loan.Id)), CategoryErrorCodes.ParentProtected);
    }
}
