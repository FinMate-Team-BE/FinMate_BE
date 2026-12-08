using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.MarketData;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.MarketData;

public class GoalMarketApplyReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(7));
    private static readonly DateTimeOffset OldBaselineAt = new(2026, 6, 1, 9, 0, 0, TimeSpan.FromHours(7));

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function273", typeof(GoalMarketApplyReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ApplyAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        var market = new Mock<IMarketDataRepository>();
        var prices = d.InputBool("hasPrice") ? [new GoldPrice { GoldKey = "sjc_bar", SellCents = 150_000_000, FirstSeenAt = Now }] : new List<GoldPrice>();
        market.Setup(m => m.ListLatestGoldPricesAsync(It.IsAny<CancellationToken>())).ReturnsAsync(prices);
        var current = d.InputString("currentTopic").Trim();
        var goal = new SavingGoal
        {
            UserId = d.InputBool("personal") ? Guid.NewGuid() : null,
            MarketTopic = current.Length == 0 ? null : current,
            MarketBaselineCents = current.Length == 0 ? null : 135_000_000,
            MarketBaselineAt = current.Length == 0 ? null : OldBaselineAt,
        };
        string? topic = d.InputString("topicArg") switch { "keep" => null, "clear" => "", var t => t };

        var act = () => new GoalMarketService(config.Object, market.Object).ApplyAsync(goal, topic, d.InputBool("targetChanged"), Now);

        if (d.ExpectedString("outcome") == "BusinessRuleException")
        {
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(GoalMarketErrorCodes.TopicUnavailable);
            goal.MarketTopic.Should().Be(current.Length == 0 ? null : current);
            return;
        }

        await act();
        var expectedTopic = d.ExpectedString("topic").Trim();
        goal.MarketTopic.Should().Be(expectedTopic.Length == 0 ? null : expectedTopic);
        var baseline = d.Expected.GetProperty("baselineCents").GetInt64();
        goal.MarketBaselineCents.Should().Be(baseline == 0 ? null : baseline);
    }
}
