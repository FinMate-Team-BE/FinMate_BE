using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Reports.Queries;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Reports;

public class SpendingForecastQueryReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function454", typeof(SpendingForecastQueryReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Forecast_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var forecast = new SpendingForecastDto(Now, Now.AddMonths(1), 100, d.Input.GetProperty("projected").GetInt64(),
            (int)d.Input.GetProperty("daysElapsed").GetInt64(), 31, 10, "medium");
        c.M<ISpendingForecaster>().Setup(f => f.ForecastCurrentMonthAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(forecast);
        var income = d.Input.GetProperty("income");
        c.M<IUserRepository>().Setup(u => u.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("userExists")
            ? new User { Id = UserId, MonthlyIncomeCents = income.ValueKind == System.Text.Json.JsonValueKind.Number ? income.GetInt64() : null }
            : null);

        var act = () => c.Create<GetSpendingForecastQueryHandler>().HandleAsync(new GetSpendingForecastQuery(UserId));

        if (d.ExpectedString("outcome") == "Success")
        {
            var r = await act();
            r.ProjectedSpendCents.Should().Be(forecast.ProjectedSpendCents);
            if (d.ExpectedString("advice") == "null") { r.Advice.Should().BeNull(); return; }
            r.Advice!.ProjectedBalanceCents.Should().Be(d.Expected.GetProperty("balance").GetInt64());
            (r.Advice.SuggestedDailyCutCents?.ToString() ?? "null").Should().Be(d.ExpectedString("dailyCut"));
        }
        else
        {
            await AssertErrorAsync(act, d);
        }
    }
}
