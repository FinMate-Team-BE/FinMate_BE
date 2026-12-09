using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Budgets;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.FinanceMethods;

/// <summary>
/// Review PR #64 (P2-6): hũ gom chi của danh mục con vào cha TRƯỚC khi bỏ dòng ≤ 0. Hoàn tiền ở con (net âm) phải trừ vào hũ của cha.
/// </summary>
public class JarSpendRollUpTests
{
    private static readonly Guid UserId = Guid.NewGuid();
    private static readonly Guid Food = Guid.NewGuid();
    private static readonly Guid Coffee = Guid.NewGuid();
    private static readonly Guid MethodId = Guid.NewGuid();

    private const string HomeLayout = """[{"type":"jars","title":"Hũ","jars":[{"key":"food","label":"Ăn uống","categories":["food"]}]}]""";
    private const string ParamDefs = """[{"key":"food","label":"Ăn uống","type":"percent","default":55,"min":0,"max":100,"userEditable":true}]""";

    private static ISystemConfigProvider Hierarchy(bool enabled)
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = enabled } }, null));
        return config.Object;
    }

    private static async Task<long> FoodJarSpentAsync(bool hierarchy)
    {
        var userMethods = new Mock<IUserMethodRepository>();
        userMethods.Setup(u => u.GetActiveAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new UserMethod { Id = Guid.NewGuid(), UserId = UserId, MethodId = MethodId, Role = UserMethodRole.Primary, Params = "{}" }]);

        var methods = new Mock<IFinanceMethodRepository>();
        methods.Setup(m => m.GetMethodsByIdsAsync(It.IsAny<IEnumerable<Guid>>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([new FinanceMethod { Id = MethodId, Code = "six_jars", Name = "Sáu hũ", ParamDefs = ParamDefs, HomeLayout = HomeLayout }]);

        var reports = new Mock<IReportRepository>();
        reports.Setup(r => r.GetCategorySpendAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new CategorySpend(Food, "Ăn uống", "food", 1_000_000, 2),
                new CategorySpend(Coffee, "Cà phê", "food_coffee", -200_000, 1),
            ]);

        var categories = new Mock<ICategoryRepository>();
        categories.Setup(c => c.GetSystemListAsync(true, It.IsAny<CancellationToken>())).ReturnsAsync(
        [
            new Category { Id = Food, Name = "Ăn uống", Slug = "food", IsSystem = true },
            new Category { Id = Coffee, Name = "Cà phê", Slug = "food_coffee", IsSystem = true, ParentCategoryId = Food },
        ]);
        categories.Setup(c => c.GetParentMapAsync(It.IsAny<Guid?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, Guid> { [Coffee] = Food });

        var thresholds = new Mock<IAlertThresholdProvider>();
        thresholds.Setup(t => t.ResolveAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AlertThresholdResolution(new AlertThresholds(70, 90), AlertThresholdSource.System));
        var safeSpend = new Mock<ISafeSpendService>();
        safeSpend.Setup(s => s.GetIncomeAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(0L);

        var service = new JarService(
            methods.Object, userMethods.Object, Mock.Of<IUserRepository>(), reports.Object, categories.Object, thresholds.Object,
            safeSpend.Object, new CategoryScopeProvider(categories.Object, Hierarchy(hierarchy)));

        var sets = await service.GetMineAsync(UserId);
        return sets.Single().Jars.Single(j => j.Key == "food").SpentCents;
    }

    [Fact]
    public async Task A_refund_in_a_child_subtracts_from_the_parent_jar_P2_6()
    {
        (await FoodJarSpentAsync(hierarchy: true)).Should().Be(800_000);
    }

    [Fact]
    public async Task Flag_off_keeps_the_jar_as_it_was_P2_6()
    {
        (await FoodJarSpentAsync(hierarchy: false)).Should().Be(1_000_000);
    }
}
