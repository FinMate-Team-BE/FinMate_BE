using FinMate.Application.Agent;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Agent;

public class LocalTemplateComposerReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset At = new(2026, 11, 9, 0, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function258", typeof(LocalTemplateComposerReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Compose_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var evidence = new List<Evidence>();
        for (var i = 0; i < (int)d.Input.GetProperty("moneyCount").GetInt64(); i++)
        {
            evidence.Add(new Evidence($"m{i}", "amount", 1_000_000 + i, "Số tiền", "VND", EvidenceSource.Confirmed, At, 1.0));
        }

        for (var i = 0; i < (int)d.Input.GetProperty("blankTextCount").GetInt64(); i++)
        {
            evidence.Add(new Evidence($"b{i}", "note", null, "   ", "text", EvidenceSource.Estimated, At, 0.5));
        }

        var claims = LocalTemplateComposer.Compose(evidence);

        claims.Count.Should().Be((int)d.Expected.GetProperty("claimCount").GetInt64());
        if (claims.Count > 0)
        {
            claims[0].Text.Should().Be(d.ExpectedString("firstText"));
        }
    }
}
