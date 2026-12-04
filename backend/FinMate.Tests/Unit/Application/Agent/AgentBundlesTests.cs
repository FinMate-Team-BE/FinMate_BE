using System.Text.Json;
using FinMate.Application.Agent;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>Gói kế hoạch: các nút cùng <c>BundleKey</c> bấm một lần. Chỉ gửi gói khi mọi nút của nó còn trong danh sách đã gửi và có ít nhất hai nút.</summary>
public class AgentBundlesTests
{
    private static SuggestedActionDto A(string kind, long amount, string? key = null) => new(kind, kind, amount, null, null, null, ["e"], BundleKey: key);

    [Fact]
    public void AllMembersShown_EmitsBundleWithTheirIndexes()
    {
        var shown = new[] { A("set_budget_limit", 1), A("create_goal", 2, "goal_cut"), A("create_goal", 3), A("set_budget_limit", 4, "goal_cut") };

        var bundles = AgentBundles.Build(shown, shown, null);

        bundles.Should().ContainSingle();
        bundles[0].Title.Should().Be("Áp dụng cả kế hoạch: tạo mục tiêu và đặt hạn mức");
        bundles[0].ActionIndexes.Should().Equal(1, 3);
    }

    [Fact]
    public void AMemberDroppedFromTheShownList_NoBundle()
    {
        var all = new[] { A("create_goal", 2, "goal_cut"), A("set_budget_limit", 4, "goal_cut") };

        AgentBundles.Build([all[0]], all, null).Should().BeEmpty();
    }

    [Fact]
    public void ASingleMember_NoBundle()
    {
        var shown = new[] { A("create_goal", 2, "goal_cut"), A("set_budget_limit", 4) };

        AgentBundles.Build(shown, shown, null).Should().BeEmpty();
    }

    [Fact]
    public void TheBundleKeyNeverGoesOnTheWire()
        => JsonSerializer.Serialize(A("create_goal", 2, "goal_cut")).Should().NotContain("goal_cut");
}
