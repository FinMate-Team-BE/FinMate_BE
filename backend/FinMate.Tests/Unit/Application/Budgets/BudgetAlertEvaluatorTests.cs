using FinMate.Application.Budgets;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Budgets;

public class BudgetAlertEvaluatorTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Sent = DateTimeOffset.UnixEpoch;
    private static readonly DateTimeOffset Now = Sent.AddMinutes(1);
    public static IEnumerable<object[]> EvaluateCases => UnitReportCaseData.Ids("Function43", typeof(BudgetAlertEvaluatorTests).FullName!);
    public static IEnumerable<object[]> MarkCases => UnitReportCaseData.Ids("Function44", typeof(BudgetAlertEvaluatorTests).FullName!);
    public static IEnumerable<object[]> ReopenCases => UnitReportCaseData.Ids("Function45", typeof(BudgetAlertEvaluatorTests).FullName!);

    [Theory, MemberData(nameof(EvaluateCases))]
    public void Evaluate_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        BudgetPeriod period = new() { LimitCents = data.Input.GetProperty("limitCents").GetInt64(), SpentCents = data.Input.GetProperty("spentCents").GetInt64(), AlertT2SentAt = data.InputBool("t2AlreadySent") ? Sent : null };
        var alert = BudgetAlertEvaluator.Evaluate(period, Guid.NewGuid(), "Food", new AlertThresholds(70, 90));
        string? level = data.Expected.GetProperty("level").GetString();
        if (level is null) alert.Should().BeNull();
        else { alert.Should().NotBeNull(); alert!.Level.Should().Be(Enum.Parse<BudgetAlertLevel>(level)); alert.Percent.Should().Be(data.Expected.GetProperty("percent").GetInt32()); }
    }

    [Theory, MemberData(nameof(MarkCases))]
    public void MarkSent_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        BudgetPeriod period = new() { UpdatedAt = Sent, AlertT1SentAt = data.InputBool("t1AlreadySent") ? Sent : null };
        BudgetAlert alert = new(Guid.NewGuid(), 0, "Title", "Body", (BudgetAlertLevel)data.Input.GetProperty("level").GetInt32());
        BudgetAlertEvaluator.MarkSent(period, alert, Now);
        period.AlertT1SentAt.Should().Be(ExpectedFlag(data, "t1")); period.AlertT2SentAt.Should().Be(ExpectedFlag(data, "t2")); period.AlertOverSentAt.Should().Be(ExpectedFlag(data, "over"));
        period.UpdatedAt.Should().Be(data.Input.GetProperty("level").GetInt32() == 99 ? Sent : Now);
    }

    [Theory, MemberData(nameof(ReopenCases))]
    public void ReopenBelow_ReportCase(string caseId)
    {
        UnitReportCaseData data = UnitReportCaseData.Load(caseId); data.Record(output);
        BudgetPeriod period = new() { LimitCents = 1_000_000, SpentCents = data.Input.GetProperty("spentCents").GetInt64(), AlertT1SentAt = Sent, AlertT2SentAt = Sent, AlertOverSentAt = Sent };
        BudgetAlertEvaluator.ReopenBelow(period, new AlertThresholds(data.Input.GetProperty("t1Pct").GetInt32(), data.Input.GetProperty("t2Pct").GetInt32()));
        period.AlertT1SentAt.Should().Be(ExpectedFlag(data, "t1")); period.AlertT2SentAt.Should().Be(ExpectedFlag(data, "t2")); period.AlertOverSentAt.Should().Be(ExpectedFlag(data, "over"));
    }

    private static DateTimeOffset? ExpectedFlag(UnitReportCaseData data, string field)
        => data.ExpectedString(field) switch { "old" => Sent, "now" => Now, "null" => null, _ => throw new InvalidOperationException("Unknown timestamp expectation.") };
}
