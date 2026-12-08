using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Agent;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>
/// Review PR #64 (P2-6): nguồn dữ liệu của trợ lý gom chi theo cha TRƯỚC khi bỏ dòng ≤ 0. Hoàn tiền ở danh mục con (net âm) phải trừ vào
/// tổng của cha; lọc trước thì cha giữ nguyên số chi gốc và trợ lý báo sai.
/// </summary>
public class RepositoryFinancialDataSourceCategoryTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Coffee = Guid.NewGuid();

    private static ISystemConfigProvider Hierarchy(bool enabled)
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = enabled } }, null));
        return config.Object;
    }

    [Fact]
    public async Task A_refund_in_a_child_subtracts_from_its_parent_in_the_assistant_view_P2_6()
    {
        // Ăn uống 1.000k; Cà phê (con) hoàn 200k nên net −200k. Đúng: Ăn uống còn 800k.
        var reports = new Mock<IReportRepository>();
        reports.Setup(r => r.GetCategorySpendAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CategorySpend(Food, "Ăn uống", "food", 1_000_000, 2),
                new CategorySpend(Coffee, "Cà phê", "food_coffee", -200_000, 1),
            ]);
        var categories = new Mock<ICategoryRepository>();
        categories.Setup(c => c.GetParentMapAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Guid> { [Coffee] = Food });
        var source = new RepositoryFinancialDataSource(
            reports.Object, Mock.Of<IFinancialAccountRepository>(), Mock.Of<IUserRepository>(),
            categoryScope: new CategoryScopeProvider(categories.Object, Hierarchy(true)));

        var rows = await source.GetCategorySpendAsync(UserId, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        rows.Should().ContainSingle(r => r.Slug == "food").Which.SpentVnd.Should().Be(800_000);
    }

    [Fact]
    public async Task Flag_off_keeps_the_child_row_as_it_was_P2_6()
    {
        var reports = new Mock<IReportRepository>();
        reports.Setup(r => r.GetCategorySpendAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CategorySpend(Food, "Ăn uống", "food", 1_000_000, 2),
                new CategorySpend(Coffee, "Cà phê", "food_coffee", -200_000, 1),
            ]);
        var source = new RepositoryFinancialDataSource(
            reports.Object, Mock.Of<IFinancialAccountRepository>(), Mock.Of<IUserRepository>(),
            categoryScope: new CategoryScopeProvider(Mock.Of<ICategoryRepository>(), Hierarchy(false)));

        var rows = await source.GetCategorySpendAsync(UserId, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30));

        rows.Should().ContainSingle(r => r.Slug == "food").Which.SpentVnd.Should().Be(1_000_000);
    }
}
