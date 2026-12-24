using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.ForecastConfig;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.ForecastConfig;

public class ForecastConfigPatchDiffReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> DiffCases => UnitReportCaseData.Ids("Function537", typeof(ForecastConfigPatchDiffReportTests).FullName!);
    public static IEnumerable<object[]> PatchCases => UnitReportCaseData.Ids("Function540", typeof(ForecastConfigPatchDiffReportTests).FullName!);

    private static readonly ForecastConfigSections Defaults = ForecastConfigSections.Of(new SystemConfigDocument());

    private static ForecastConfigSections Sections(string changes)
        => changes == "{}" ? Defaults : ForecastConfigPatch.Apply(Defaults, JsonDocument.Parse(changes).RootElement);

    private static string Describe(IEnumerable<ForecastConfigChange> changes)
        => string.Join(";", changes.Select(c => $"{c.Path}:{c.Before?.ToJsonString()}->{c.After?.ToJsonString()}"));

    [Theory, MemberData(nameof(DiffCases))]
    public void Compute_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);

        var changes = ForecastConfigDiff.Compute(Sections(d.InputString("before")), Sections(d.InputString("after")));

        Describe(changes).Should().Be(d.ExpectedString("changes"));
    }

    [Theory, MemberData(nameof(PatchCases))]
    public async Task Apply_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var changes = JsonDocument.Parse(d.InputString("changes")).RootElement;

        var act = () => Task.FromResult(ForecastConfigPatch.Apply(Defaults, changes));

        if (d.ExpectedString("outcome") != "Success")
        {
            await ReportServiceMocks.AssertErrorAsync(act, d);
            return;
        }

        var result = await act();
        Describe(ForecastConfigDiff.Compute(Defaults, result)).Should().Be(d.ExpectedString("changes"));
    }
}
