using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Xunit.Abstractions;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class RecurringCompletionReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset Now = new(2026, 11, 2, 3, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function236", typeof(RecurringCompletionReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public void Apply_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        RecurringStatus status = Enum.Parse<RecurringStatus>(d.InputString("status"));
        RecurringItem item = new()
        {
            Id = Guid.NewGuid(),
            Direction = RecurringDirection.Outflow,
            Name = "Trả góp",
            CounterpartyKey = "fe credit",
            AmountCents = 1_200_000,
            Cadence = RecurringCadence.Monthly,
            NextDueDate = new DateOnly(2026, 11, 15),
            AnchorDay = 15,
            TotalOccurrences = (int?)d.InputNullableLong("totalOccurrences"),
            PrepaidOccurrences = (int)d.Input.GetProperty("prepaid").GetInt64(),
            LivePaymentCount = (int)d.Input.GetProperty("livePayments").GetInt64(),
            Status = status,
            SettledEarly = d.InputBool("settledEarly"),
            CompletedAt = status == RecurringStatus.Completed ? Now.AddDays(-1) : null,
        };

        bool changed = RecurringCompletion.Apply(item, Today, Now);

        changed.Should().Be(d.Expected.GetProperty("changed").GetBoolean());
        item.Status.Should().Be(Enum.Parse<RecurringStatus>(d.ExpectedString("status")));
    }
}
