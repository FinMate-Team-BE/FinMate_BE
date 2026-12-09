using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Reports.Queries;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Reports;

public class GetCategoryBreakdownQueryHandlerTests
{
    private readonly Mock<IReportRepository> _reportRepository = new();
    private readonly GetCategoryBreakdownQueryHandler _handler;

    public GetCategoryBreakdownQueryHandlerTests()
    {
        _handler = new GetCategoryBreakdownQueryHandler(_reportRepository.Object);
    }

    private void SetupSpend(params CategorySpend[] spend)
        => _reportRepository.Setup(r => r.GetCategorySpendAsync(
                It.IsAny<Guid>(), It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(spend.ToList());

    private Task<CategoryBreakdownDto> HandleAsync()
        => _handler.HandleAsync(new GetCategoryBreakdownQuery(Guid.NewGuid(), 2026, 9));

    private static ISystemConfigProvider Hierarchy(bool enabled)
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = enabled } }, null));
        return config.Object;
    }

    // Phase 108: features.categoryHierarchy tắt (mặc định) thì ?groupByParent= vẫn nhận nhưng không đổi kết quả.
    [Fact]
    public async Task GroupByParent_IsIgnoredWhileTheHierarchyFlagIsOff()
    {
        var food = new FinMate.Domain.Entities.Category { Id = Guid.NewGuid(), Name = "Ăn uống", Slug = "food", IsSystem = true };
        var coffee = new FinMate.Domain.Entities.Category { Id = Guid.NewGuid(), Name = "Cà phê", Slug = "food_coffee", ParentCategoryId = food.Id, IsSystem = true };
        var categories = new Mock<ICategoryRepository>();
        categories.Setup(c => c.GetListForUserAsync(It.IsAny<Guid>(), true, It.IsAny<CancellationToken>())).ReturnsAsync([food, coffee]);
        SetupSpend(new CategorySpend(food.Id, "Ăn uống", "food", 300_000, 2), new CategorySpend(coffee.Id, "Cà phê", "food_coffee", 200_000, 3));
        var handler = new GetCategoryBreakdownQueryHandler(_reportRepository.Object, null, new CategoryScopeProvider(categories.Object, Hierarchy(false)));

        var grouped = await handler.HandleAsync(new GetCategoryBreakdownQuery(Guid.NewGuid(), 2026, 9, "expense", true));

        grouped.Items.Should().HaveCount(2);
    }

    [Fact]
    public async Task GroupByParent_AddsChildrenIntoTheirParent_AndLeavesTheDefaultPerCategory()
    {
        var food = new FinMate.Domain.Entities.Category { Id = Guid.NewGuid(), Name = "Ăn uống", Slug = "food", IsSystem = true };
        var coffee = new FinMate.Domain.Entities.Category { Id = Guid.NewGuid(), Name = "Cà phê", Slug = "food_coffee", ParentCategoryId = food.Id, IsSystem = true };
        var fuel = new FinMate.Domain.Entities.Category { Id = Guid.NewGuid(), Name = "Xăng xe", Slug = "transport_fuel", IsSystem = true };
        var categories = new Mock<ICategoryRepository>();
        categories.Setup(c => c.GetListForUserAsync(It.IsAny<Guid>(), true, It.IsAny<CancellationToken>())).ReturnsAsync([food, coffee, fuel]);
        SetupSpend(
            new CategorySpend(food.Id, "Ăn uống", "food", 300_000, 2),
            new CategorySpend(coffee.Id, "Cà phê", "food_coffee", 200_000, 3),
            new CategorySpend(fuel.Id, "Xăng xe", "transport_fuel", 500_000, 1));
        categories.Setup(c => c.GetParentMapAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>())).ReturnsAsync(new Dictionary<Guid, Guid> { [coffee.Id] = food.Id });
        var handler = new GetCategoryBreakdownQueryHandler(_reportRepository.Object, null, new CategoryScopeProvider(categories.Object, Hierarchy(true)));

        var grouped = await handler.HandleAsync(new GetCategoryBreakdownQuery(Guid.NewGuid(), 2026, 9, "expense", true));
        var flat = await handler.HandleAsync(new GetCategoryBreakdownQuery(Guid.NewGuid(), 2026, 9));

        grouped.Items.Should().HaveCount(2);
        grouped.Items.Single(i => i.CategorySlug == "food").SpentCents.Should().Be(500_000);
        grouped.Items.Single(i => i.CategorySlug == "food").TransactionCount.Should().Be(5);
        grouped.TotalSpentCents.Should().Be(1_000_000);
        flat.Items.Should().HaveCount(3);
    }

    [Fact]
    public async Task Handle_NoSpending_ReturnsEmptyWithZeroTotal()
    {
        SetupSpend();

        var result = await HandleAsync();

        result.TotalSpentCents.Should().Be(0);
        result.Items.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_EvenSplit_GivesExactPercentages()
    {
        SetupSpend(
            new CategorySpend(Guid.NewGuid(), "Ăn uống", "food", 600_000),
            new CategorySpend(Guid.NewGuid(), "Di chuyển", "transport", 400_000));

        var result = await HandleAsync();

        result.TotalSpentCents.Should().Be(1_000_000);
        result.Items.Select(i => i.Percent).Should().Equal(60, 40);
    }

    [Fact]
    public async Task Handle_PercentagesAlwaysSumToOneHundred_EvenWhenTheyDoNotDivideEvenly()
    {
        // Ba phần bằng nhau: làm tròn xuống cho 33+33+33 = 99, thiếu 1.
        SetupSpend(
            new CategorySpend(Guid.NewGuid(), "A", "a", 100),
            new CategorySpend(Guid.NewGuid(), "B", "b", 100),
            new CategorySpend(Guid.NewGuid(), "C", "c", 100));

        var result = await HandleAsync();

        result.Items.Sum(i => i.Percent).Should().Be(100);
    }

    [Fact]
    public async Task Handle_RoundingRemainder_GoesToTheLargestCategory()
    {
        var biggest = Guid.NewGuid();
        SetupSpend(
            new CategorySpend(biggest, "A", "a", 500),
            new CategorySpend(Guid.NewGuid(), "B", "b", 251),
            new CategorySpend(Guid.NewGuid(), "C", "c", 249));

        var result = await HandleAsync();

        // 50 + 25 + 24 = 99; phần thiếu dồn vào mục lớn nhất nên nó thành 51.
        result.Items.Sum(i => i.Percent).Should().Be(100);
        result.Items.Single(i => i.CategoryId == biggest).Percent.Should().Be(51);
    }

    [Fact]
    public async Task Handle_UncategorizedSpend_IsLabelledNotDropped()
    {
        SetupSpend(
            new CategorySpend(Guid.NewGuid(), "Ăn uống", "food", 700_000),
            new CategorySpend(null, null, null, 300_000));

        var result = await HandleAsync();

        var uncategorized = result.Items.Single(i => i.CategoryId is null);
        uncategorized.CategoryName.Should().Be("Chưa phân loại");
        uncategorized.CategorySlug.Should().BeNull();
        uncategorized.Percent.Should().Be(30);
    }

    [Fact]
    public async Task Handle_ReturnsVietnamLocalPeriodBounds()
    {
        SetupSpend();

        var result = await HandleAsync();

        result.PeriodStart.Offset.Should().Be(TimeSpan.FromHours(7));
        result.PeriodStart.Day.Should().Be(1);
        result.PeriodStart.Month.Should().Be(9);
    }
}
