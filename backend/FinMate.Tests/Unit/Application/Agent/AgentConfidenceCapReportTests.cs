using FinMate.Application.Agent;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Agent;

public class AgentConfidenceCapReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function252", typeof(AgentConfidenceCapReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void ConfidenceCap_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        EvidenceSource source = (EvidenceSource)(int)d.Input.GetProperty("sourceValue").GetInt64();

        Func<double> act = () => AgentLimits.ConfidenceCap(source);

        if (d.ExpectedString("outcome") == "ArgumentOutOfRangeException")
        {
            act.Should().Throw<ArgumentOutOfRangeException>();
            return;
        }

        act().Should().Be(d.Expected.GetProperty("cap").GetDouble());
    }
}
