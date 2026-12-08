using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Agent;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Agent;

public class PreliminaryCapacityReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 11, 7, 10, 0, 0, TimeSpan.FromHours(7));

    public static IEnumerable<object[]> GetCases => UnitReportCaseData.Ids("Function260", typeof(PreliminaryCapacityReportTests).FullName!);

    public static IEnumerable<object[]> SurveySpendCases => UnitReportCaseData.Ids("Function261", typeof(PreliminaryCapacityReportTests).FullName!);

    [Theory]
    [MemberData(nameof(GetCases))]
    public async Task GetAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        long L(string k) => d.Input.GetProperty(k).GetInt64();
        var users = new Mock<IUserRepository>();
        users.Setup(u => u.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new User { MonthlyIncomeCents = L("incomeVnd") });
        var mine = new List<UserMethodDto>();
        if (L("methodSavingPct") > 0)
        {
            mine.Add(new UserMethodDto(Guid.NewGuid(), new MethodDto("code", "Phong bì", "", "primary", "TrackOnly", "", [], []), "primary", "survey", new Dictionary<string, long>(), new Dictionary<string, long> { ["saving_pct"] = L("methodSavingPct") }, Now));
        }

        var methods = new Mock<IUserMethodService>();
        methods.Setup(m => m.GetMineAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((IReadOnlyList<UserMethodDto>)mine);
        var surveys = new Mock<ISurveyRepository>();
        surveys.Setup(r => r.GetAnswersAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(
            [new UserSurveyAnswer { QuestionCode = "avg_monthly_spend", OptionCode = "B" }, new UserSurveyAnswer { QuestionCode = "month_end_balance", OptionCode = "C" }]);
        var spendEstimate = L("surveySpendVnd") > 0 ? new Dictionary<string, long> { ["avg_monthly_spend:B"] = L("surveySpendVnd") } : new Dictionary<string, long>();
        var share = L("surveySharePct") >= 0 ? new Dictionary<string, int> { ["month_end_balance:C"] = (int)L("surveySharePct") } : new Dictionary<string, int>();
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(
            new SystemConfigSnapshot(1, new SystemConfigDocument { Agent = new AgentSettings { SurveySavingShare = share, SurveySpendEstimate = spendEstimate } }, null));
        var spend = Enumerable.Repeat(L("spendPerMonthVnd"), (int)L("spendMonths")).ToArray();
        var series = new MonthlySeries(spend.Select(_ => 0L).ToArray(), spend);

        var result = await new PreliminaryCapacityService(users.Object, methods.Object, surveys.Object, config.Object).GetAsync(Guid.NewGuid(), series);

        var basis = d.ExpectedString("basis");
        if (basis == "Null")
        {
            result.Should().BeNull();
            return;
        }

        result!.Basis.ToString().Should().Be(basis);
        var capacity = d.Expected.GetProperty("capacityVnd").GetInt64();
        result.Capacity.Should().Be(capacity == -1 ? null : capacity);
    }

    [Theory]
    [MemberData(nameof(SurveySpendCases))]
    public void SurveySpend_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var configured = d.Input.GetProperty("configuredSpendVnd").GetInt64();
        var settings = new AgentSettings { SurveySpendEstimate = configured > 0 ? new Dictionary<string, long> { ["avg_monthly_spend:B"] = configured } : new Dictionary<string, long>() };
        var option = d.InputString("answeredOption").Trim();
        IReadOnlyList<UserSurveyAnswer> answers = option.Length == 0 ? [] : [new UserSurveyAnswer { QuestionCode = "avg_monthly_spend", OptionCode = option }];

        var spend = PreliminaryCapacityService.SurveySpend(answers, settings);

        var expected = d.Expected.GetProperty("spendVnd").GetInt64();
        spend.Should().Be(expected < 0 ? null : expected);
    }
}
