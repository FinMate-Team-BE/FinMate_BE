using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class IncomeForecastReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function235", typeof(IncomeForecastReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GetAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IRecurringItemRepository> items = new();
        Mock<IForecastDataRepository> data = new();
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        string itemKind = d.InputString("itemDirection");
        List<RecurringItem> active = itemKind == "none" ? [] :
        [
            new RecurringItem
            {
                Id = Guid.NewGuid(),
                UserId = UserId,
                Direction = Enum.Parse<RecurringDirection>(itemKind),
                Name = "Lương",
                CounterpartyKey = "cong ty",
                AmountCents = 15_000_000,
                Cadence = RecurringCadence.Monthly,
                NextDueDate = Today.AddDays((int)d.Input.GetProperty("itemDueOffsetDays").GetInt64()),
                AnchorDay = Today.AddDays((int)d.Input.GetProperty("itemDueOffsetDays").GetInt64()).Day,
                Status = RecurringStatus.Active,
            },
        ];
        items.Setup(r => r.ListAsync(UserId, RecurringStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync(active);
        items.Setup(r => r.ListAsync(UserId, RecurringStatus.Completed, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        DateOnly thisMonth = new(Today.Year, Today.Month, 1);
        int creditMonths = (int)d.Input.GetProperty("irregularCreditMonths").GetInt64();
        List<ForecastTransaction> history = [.. Enumerable.Range(1, creditMonths).Select(i => Credit(thisMonth.AddMonths(-i), 3_000_000, "Khách"))];
        data.Setup(r => r.GetTransactionsAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync(history);
        DateTimeOffset now = new(Today.ToDateTime(new TimeOnly(9, 0)), VietnamTime.Offset);
        IncomeForecastService service = new(items.Object, data.Object, config.Object, () => now);

        IncomeForecastDto result = await service.GetAsync(UserId);

        result.IsRegular.Should().Be(d.Expected.GetProperty("isRegular").GetBoolean());
        result.Upcoming.Should().HaveCount(d.Expected.GetProperty("upcoming").GetInt32());
        result.Late.Should().HaveCount(d.Expected.GetProperty("late").GetInt32());
        (result.Irregular is not null).Should().Be(d.Expected.GetProperty("hasIrregular").GetBoolean());
        items.Verify(r => r.ListAsync(UserId, RecurringStatus.Completed, It.IsAny<CancellationToken>()), result.IsRegular ? Times.Never() : Times.Once());
    }
}
