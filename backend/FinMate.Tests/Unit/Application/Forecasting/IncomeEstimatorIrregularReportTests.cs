using FinMate.Application.Forecasting;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class IncomeEstimatorIrregularReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function234", typeof(IncomeEstimatorIrregularReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Irregular_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        DateOnly thisMonth = new(Today.Year, Today.Month, 1);
        int historyMonths = (int)d.Input.GetProperty("historyMonths").GetInt64();
        long amount = d.Input.GetProperty("monthlyAmountCents").GetInt64();
        string kind = d.InputString("rowKind");
        List<ForecastTransaction> history = [];
        for (int i = 1; i <= historyMonths; i++)
        {
            DateOnly date = thisMonth.AddMonths(-i);
            history.Add(kind switch
            {
                "debit" => Debit(date, amount),
                "excluded" => Credit(date, amount) with { ExcludedFromForecast = true },
                _ => Credit(date, amount),
            });
        }

        long thisMonthAmount = d.Input.GetProperty("receivedThisMonthCents").GetInt64();
        if (thisMonthAmount > 0)
        {
            history.Add(Credit(thisMonth, thisMonthAmount));
        }

        IrregularIncomeDto? result = IncomeEstimator.Irregular(history, [], Today, (int)d.Input.GetProperty("windowMonths").GetInt64(), Rules);

        if (d.ExpectedString("outcome") == "Null")
        {
            result.Should().BeNull();
            return;
        }

        result.Should().NotBeNull();
        result!.ConservativeMonthlyCents.Should().Be(d.Expected.GetProperty("conservative").GetInt64());
        result.AverageMonthlyCents.Should().Be(d.Expected.GetProperty("average").GetInt64());
        result.MonthsUsed.Should().Be(d.Expected.GetProperty("monthsUsed").GetInt32());
        result.ReceivedThisMonthCents.Should().Be(thisMonthAmount);
    }
}
