using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.MarketData;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.MarketData;

public class FuelValidatorReportTests(ITestOutputHelper output)
{
    private static readonly MarketDataSettings Settings = new();

    public static IEnumerable<object[]> TableCases => UnitReportCaseData.Ids("Function266", typeof(FuelValidatorReportTests).FullName!);

    public static IEnumerable<object[]> ChangeCases => UnitReportCaseData.Ids("Function267", typeof(FuelValidatorReportTests).FullName!);

    [Theory]
    [MemberData(nameof(TableCases))]
    public void ValidateTable_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var region1 = d.Input.GetProperty("region1PriceCents").GetInt64();
        var region2 = d.Input.GetProperty("region2PriceCents").GetInt64();
        var keys = FuelKeys.Required.Take((int)d.Input.GetProperty("requiredFuelCount").GetInt64());
        var readings = keys.Select(k => new FuelReading(k, region1, region2)).ToList();

        var error = FuelReadingValidator.ValidateTable(readings, Settings);

        (error ?? "").Should().Be(d.ExpectedString("error").Trim());
    }

    [Theory]
    [MemberData(nameof(ChangeCases))]
    public void ChangeIsPlausible_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);

        var plausible = FuelReadingValidator.ChangeIsPlausible(d.Input.GetProperty("previous").GetInt64(), d.Input.GetProperty("next").GetInt64(), Settings);

        plausible.Should().Be(d.Expected.GetProperty("plausible").GetBoolean());
    }
}
