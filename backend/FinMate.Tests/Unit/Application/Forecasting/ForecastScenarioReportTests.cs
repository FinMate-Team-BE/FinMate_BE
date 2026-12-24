using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class ForecastScenarioReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function230", typeof(ForecastScenarioReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RunScenarioAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IFinancialAccountRepository> accounts = new();
        Mock<IRecurringItemRepository> items = new();
        Mock<IForecastDataRepository> data = new();
        Mock<IBudgetRepository> budgets = new();
        Mock<IUserRepository> users = new();
        Mock<IGoalPlanningService> goals = new();
        Mock<ISystemConfigProvider> config = new();
        users.Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = UserId, MonthlyIncomeCents = 20_000_000 });
        items.Setup(r => r.ListAsync(UserId, It.IsAny<RecurringStatus>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        data.Setup(r => r.GetTransactionsAsync(UserId, It.IsAny<DateOnly>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        budgets.Setup(r => r.GetListForUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        accounts.Setup(r => r.GetListByUserAsync(UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync([new FinancialAccount { Id = Guid.NewGuid(), UserId = UserId, AccountName = "Ví", BalanceCents = 1_000_000, IncludeInForecast = true }]);
        DateTimeOffset now = new(Today.ToDateTime(new TimeOnly(9, 0)), VietnamTime.Offset);
        ForecastService service = new(accounts.Object, items.Object, data.Object, budgets.Object, users.Object, goals.Object, config.Object, Mock.Of<ICacheService>(), () => now);

        int count = (int)d.Input.GetProperty("itemCount").GetInt64();
        int labelLength = (int)d.Input.GetProperty("labelLength").GetInt64();
        string label = labelLength == 0 ? d.InputString("label") : new string('x', labelLength);
        ScenarioItem item = new(
            Today.AddDays((int)d.Input.GetProperty("itemDayOffset").GetInt64()),
            d.Input.GetProperty("amountCents").GetInt64(),
            Enum.Parse<RecurringDirection>(d.InputString("direction")),
            label);
        CashflowScenarioCommand command = new(UserId, null, Today.AddDays(5), [.. Enumerable.Repeat(item, count)]);

        Func<Task<CashflowForecastDto>> act = () => service.RunScenarioAsync(command);
        if (d.ExpectedString("outcome") == "BusinessRuleException")
        {
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(ForecastErrorCodes.ScenarioInvalid);
            return;
        }

        CashflowForecastDto result = await act();
        result.EndBalanceCents.Should().Be(d.Expected.GetProperty("endBalance").GetInt64());
        accounts.Verify(r => r.UpdateAsync(It.IsAny<FinancialAccount>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
