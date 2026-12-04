using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Agent;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>Thẻ "Tạo quỹ khẩn cấp" sau runway / stress_test: chỉ khi số dư đủ sống ít hơn N tháng và chưa có mục tiêu cùng tên.</summary>
public class EmergencyFundTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 3, 10, 0, 0, TimeSpan.FromHours(7));

    // thu 15M, chi 10M mỗi tháng, 6 tháng; số dư 20M → runway 2 tháng (chi Q90 = 10M)
    private static InMemoryFinancialDataSource Source(long balance = 20_000_000)
        => new([15_000_000, 15_000_000, 15_000_000, 15_000_000, 15_000_000, 15_000_000], [10_000_000, 10_000_000, 10_000_000, 10_000_000, 10_000_000, 10_000_000], balance);

    private static ISystemConfigProvider Config(int months = 3)
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument { Agent = new AgentSettings { EmergencyFundMonths = months } }, null));
        return config.Object;
    }

    private static ISavingGoalRepository Goals(params SavingGoal[] active)
    {
        var goals = new Mock<ISavingGoalRepository>();
        goals.Setup(g => g.GetListForUserAsync(It.IsAny<Guid>(), SavingGoalStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync(active.ToList());
        return goals.Object;
    }

    private static JsonElement Args(object args) => JsonDocument.Parse(JsonSerializer.Serialize(args)).RootElement.Clone();

    private static Task<ToolResult> Runway(InMemoryFinancialDataSource source, ISavingGoalRepository goals, ISystemConfigProvider config)
        => new RunwayTool(source, goals, config).RunAsync(new ToolContext(Guid.NewGuid(), Now), Args(new { }));

    private static void ShouldHaveEmergencyCard(ToolResult result)
    {
        var action = result.Actions.Should().ContainSingle().Subject;
        action.Kind.Should().Be(SuggestedActionKinds.CreateGoal);
        action.AmountVnd.Should().Be(30_000_000);
        action.Name.Should().Be("Quỹ khẩn cấp");
        action.Date.Should().Be("2027-12-03");
        action.EvidenceIds.Should().Equal("emergency_target");
        result.Evidence.Single(e => e.Id == "emergency_target").ValueVnd.Should().Be(30_000_000);
    }

    [Fact]
    public async Task Runway_BelowSetting_AddsEmergencyGoalCard()
        => ShouldHaveEmergencyCard(await Runway(Source(), Goals(), Config()));

    [Fact]
    public async Task Runway_AtOrAboveSetting_NoCard()
        => (await Runway(Source(30_000_000), Goals(), Config())).Actions.Should().BeNullOrEmpty();

    [Fact]
    public async Task Runway_ActiveGoalWithSameName_NoCard()
        => (await Runway(Source(), Goals(new SavingGoal { Name = " quỹ khẩn cấp ", Status = SavingGoalStatus.Active }), Config())).Actions.Should().BeNullOrEmpty();

    [Fact]
    public async Task Runway_SettingZero_NoCard()
        => (await Runway(Source(), Goals(), Config(0))).Actions.Should().BeNullOrEmpty();

    [Fact]
    public async Task Amount_RoundsUpToThousand()
    {
        var source = new InMemoryFinancialDataSource([15_000_000, 15_000_000, 15_000_000, 15_000_000, 15_000_000, 15_000_000], [9_999_500, 9_999_500, 9_999_500, 9_999_500, 9_999_500, 9_999_500], 1_000_000);

        (await Runway(source, Goals(), Config())).Actions!.Single().AmountVnd.Should().Be(29_999_000); // 3 × 9.999.500 = 29.998.500 → 29.999.000
    }

    [Fact]
    public async Task StressTest_BelowSetting_AddsSameCard()
        => ShouldHaveEmergencyCard(await new StressTestTool(Source(), Goals(), Config())
            .RunAsync(new ToolContext(Guid.NewGuid(), Now), Args(new { months = 6, income_drop_percent = 30 })));
}
