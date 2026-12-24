using FinMate.Application.Budgets.Queries;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Budgets;

public class GetBudgetSummaryReportTests(ITestOutputHelper output)
{
    private const int Year = 2026;
    private const int Month = 11;
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid BudgetId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid CategoryId = Guid.Parse("22222222-2222-2222-2222-222222222222");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function209", typeof(GetBudgetSummaryReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        string key = CacheKeys.BudgetSummary(UserId, Year, Month);
        Mock<ICacheService> cache = new();
        Mock<IBudgetRepository> repository = new();
        BudgetSummaryDto cachedDto = new(DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, null, []);
        cache.Setup(c => c.GetAsync<BudgetSummaryDto>(key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("cached") ? cachedDto : null);

        List<Budget> budgets = [];
        List<BudgetPeriod> periods = [];
        if (d.InputBool("hasBudget"))
        {
            budgets.Add(new Budget
            {
                Id = BudgetId,
                UserId = UserId,
                CategoryId = d.InputBool("isTotal") ? null : CategoryId,
                LimitCents = d.Input.GetProperty("budgetLimit").GetInt64(),
            });
            if (d.InputBool("hasPeriod"))
            {
                periods.Add(new BudgetPeriod
                {
                    BudgetId = BudgetId,
                    LimitCents = d.Input.GetProperty("periodLimit").GetInt64(),
                    SpentCents = d.Input.GetProperty("spent").GetInt64(),
                });
            }
        }
        repository.Setup(r => r.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(budgets);
        repository.Setup(r => r.GetPeriodsForUserAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(periods);

        GetBudgetSummaryQueryHandler handler = new(repository.Object, cache.Object);
        BudgetSummaryDto result = await handler.HandleAsync(new GetBudgetSummaryQuery(UserId, Year, Month));

        if (d.InputBool("cached"))
        {
            result.Should().BeSameAs(cachedDto);
            repository.Verify(r => r.GetListForUserAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
            cache.Verify(c => c.SetAsync(It.IsAny<string>(), It.IsAny<BudgetSummaryDto>(), It.IsAny<TimeSpan>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        cache.Verify(c => c.SetAsync(key, result, CacheKeys.BudgetSummaryTtl, It.IsAny<CancellationToken>()), Times.Once);
        result.PeriodStart.Offset.Should().Be(VietnamTime.Offset);
        int expectedTotal = d.Expected.GetProperty("totalCount").GetInt32();
        int expectedCategories = d.Expected.GetProperty("categoryCount").GetInt32();
        (result.TotalBudget is null ? 0 : 1).Should().Be(expectedTotal);
        result.CategoryBudgets.Should().HaveCount(expectedCategories);
        if (expectedTotal + expectedCategories == 0)
        {
            return;
        }

        BudgetSummaryItemDto item = result.TotalBudget ?? result.CategoryBudgets[0];
        item.BudgetId.Should().Be(BudgetId);
        item.LimitCents.Should().Be(d.Expected.GetProperty("limit").GetInt64());
        item.SpentCents.Should().Be(d.Expected.GetProperty("spent").GetInt64());
        item.RemainingCents.Should().Be(d.Expected.GetProperty("remaining").GetInt64());
        item.PercentUsed.Should().Be(d.Expected.GetProperty("percent").GetInt32());
        item.IsOverLimit.Should().Be(d.Expected.GetProperty("over").GetBoolean());
    }
}
