using FinMate.Application.Common.Interfaces;
using FinMate.Application.Reports.Queries;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Reports;

public class CategoryBreakdownReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function451", typeof(CategoryBreakdownReportTests).FullName!);

    private static readonly Guid CatA = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000001");
    private static readonly Guid CatB = Guid.Parse("aaaaaaaa-0000-0000-0000-000000000002");

    // "A:600,B:300,U:100" — U là chưa phân loại.
    private static List<CategorySpend> Parse(string s) => s.Length == 0 ? [] : s.Split(',').Select(p =>
    {
        var (k, v) = (p.Split(':')[0], long.Parse(p.Split(':')[1]));
        return k switch
        {
            "A" => new CategorySpend(CatA, "Ăn uống", "food", v, 2),
            "B" => new CategorySpend(CatB, "Đi lại", "transport", v, 1),
            _ => new CategorySpend(null, null, null, v, 1),
        };
    }).ToList();

    [Theory, MemberData(nameof(Cases))]
    public async Task Breakdown_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var income = d.InputString("type") == "income";
        var cur = Parse(d.InputString("current"));
        var prev = Parse(d.InputString("previous"));
        var nov1 = new DateOnly(2026, 11, 1);
        var setup = income
            ? c.M<IReportRepository>().Setup(r => r.GetCategoryIncomeAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            : c.M<IReportRepository>().Setup(r => r.GetCategorySpendAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()));
        setup.ReturnsAsync((Guid _, DateOnly from, DateOnly _, CancellationToken _) => from == nov1 ? cur : prev);

        var mode = d.InputString("budget");
        var budget = new Budget { Id = EntityId, UserId = UserId, CategoryId = mode == "nocategory" ? null : CatA, LimitCents = 500,
            CreatedAt = mode == "future" ? new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero) : new DateTimeOffset(2026, 10, 1, 0, 0, 0, TimeSpan.Zero) };
        c.M<IBudgetRepository>().Setup(r => r.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(mode == "none" ? [] : [budget]);
        c.M<IBudgetRepository>().Setup(r => r.GetPeriodsForUserAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(mode == "snapshot" ? [new BudgetPeriod { BudgetId = EntityId, LimitCents = 1000, SpentCents = 600 }] : []);

        var handler = new GetCategoryBreakdownQueryHandler(c.M<IReportRepository>().Object, c.M<IBudgetRepository>().Object);
        var r = await handler.HandleAsync(new GetCategoryBreakdownQuery(UserId, 2026, 11, income ? "income" : "expense"));

        r.TotalSpentCents.Should().Be(d.Expected.GetProperty("total").GetInt64());
        string.Join("|", r.Items.Select(i => i.Percent)).Should().Be(d.ExpectedString("percents"));
        string.Join("|", r.Items.Select(i => i.SavedCents)).Should().Be(d.ExpectedString("saved"));
        string.Join("|", r.Items.Select(i => i.CategoryName)).Should().Be(d.ExpectedString("names"));
        var a = r.Items.FirstOrDefault(i => i.CategoryId == CatA);
        (a?.BudgetLimitCents?.ToString() ?? "null").Should().Be(d.ExpectedString("budgetLimit"));
        r.PeriodStart.Should().Be(new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(7)));
    }
}
