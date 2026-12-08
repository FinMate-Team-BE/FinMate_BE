using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Categories;

/// <summary>Phase 109: một chỗ mở rộng danh mục cha–con. Cha A (Ăn uống), con C (Cà phê), D (Trà sữa); E đứng riêng.</summary>
public class CategoryScopeTests
{
    private static readonly Guid A = Guid.NewGuid(), C = Guid.NewGuid(), D = Guid.NewGuid(), E = Guid.NewGuid(), U = Guid.NewGuid();
    private static readonly Dictionary<Guid, Guid> ParentOf = new() { [C] = A, [D] = A };

    [Fact]
    public void Expand_parent_includes_children()
        => CategoryScope.Expand(A, ParentOf).Should().BeEquivalentTo([A, C, D]);

    [Fact]
    public void Expand_leaf_is_itself()
        => CategoryScope.Expand(C, ParentOf).Should().Equal(C);

    [Fact]
    public void WithParent_child_includes_parent()
        => CategoryScope.WithParent(C, ParentOf).Should().BeEquivalentTo([C, A]);

    [Fact]
    public void WithParent_root_is_itself()
        => CategoryScope.WithParent(E, ParentOf).Should().Equal(E);

    [Fact]
    public void RollUp_adds_children_into_parent_and_keeps_total()
    {
        var rows = new Dictionary<Guid, long> { [A] = 1_000, [C] = 500, [D] = 200, [E] = 300 };

        var rolled = CategoryScope.RollUp(rows, ParentOf);

        rolled.Should().BeEquivalentTo(new Dictionary<Guid, long> { [A] = 1_700, [E] = 300 });
        rolled.Values.Sum().Should().Be(rows.Values.Sum());
    }

    [Fact]
    public void RollUp_child_without_parent_row_creates_parent_row()
        => CategoryScope.RollUp(new Dictionary<Guid, long> { [C] = 500 }, ParentOf)
            .Should().BeEquivalentTo(new Dictionary<Guid, long> { [A] = 500 });

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Provider_reads_flag_and_loads_map_once_per_request(bool enabled)
    {
        var repository = new Mock<ICategoryRepository>();
        repository.Setup(r => r.GetParentMapAsync(U, It.IsAny<CancellationToken>())).ReturnsAsync(ParentOf);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = enabled } }, null));
        var scope = new CategoryScopeProvider(repository.Object, config.Object);

        var down = await scope.ExpandAsync(U, A);
        var up = await scope.WithParentAsync(U, C);
        var map = await scope.ParentMapAsync(U);

        if (enabled)
        {
            down.Should().BeEquivalentTo([A, C, D]);
            up.Should().BeEquivalentTo([C, A]);
            map.Should().HaveCount(2);
            repository.Verify(r => r.GetParentMapAsync(U, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            down.Should().Equal(A);
            up.Should().Equal(C);
            map.Should().BeEmpty();
            repository.Verify(r => r.GetParentMapAsync(U, It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task RollUpAsync_folds_child_rows_into_parent_with_parent_name(bool enabled)
    {
        var repository = new Mock<ICategoryRepository>();
        repository.Setup(r => r.GetParentMapAsync(U, It.IsAny<CancellationToken>())).ReturnsAsync(ParentOf);
        repository.Setup(r => r.GetByIdAsync(A, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FinMate.Domain.Entities.Category { Id = A, Name = "Ăn uống", Slug = "food" });
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(
            0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = enabled } }, null));
        var rows = new List<CategorySpend>
        {
            new(C, "Cà phê", "coffee", 500, 2), new(D, "Trà sữa", "milk_tea", 200, 1), new(E, "Giải trí", "fun", 300, 1), new(null, null, null, 50, 1),
        };

        var rolled = await new CategoryScopeProvider(repository.Object, config.Object).RollUpAsync(U, rows);

        if (enabled)
        {
            rolled.Should().BeEquivalentTo(new List<CategorySpend>
            {
                new(A, "Ăn uống", "food", 700, 3), new(E, "Giải trí", "fun", 300, 1), new(null, null, null, 50, 1),
            });
        }
        else
        {
            rolled.Should().BeEquivalentTo(rows);
        }

        rolled.Sum(r => r.SpentCents).Should().Be(rows.Sum(r => r.SpentCents));
    }
}
