using FinMate.Application.FinanceMethods;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.FinanceMethods;

public class ShowIfEvaluatorReportTests(ITestOutputHelper output)
{
    private const string GoalQuestion = "goal";
    private const string MonthEndQuestion = "month_end";

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function218", typeof(ShowIfEvaluatorReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void IsVisible_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Dictionary<string, string> answers = [];
        string? goal = d.InputNullableString("goalAnswer");
        string? monthEnd = d.InputNullableString("monthEndAnswer");
        if (goal is not null)
        {
            answers[GoalQuestion] = goal;
        }

        if (monthEnd is not null)
        {
            answers[MonthEndQuestion] = monthEnd;
        }

        bool visible = ShowIfEvaluator.IsVisible(d.InputNullableString("showIf"), answers);

        visible.Should().Be(d.Expected.GetProperty("visible").GetBoolean());
    }
}
