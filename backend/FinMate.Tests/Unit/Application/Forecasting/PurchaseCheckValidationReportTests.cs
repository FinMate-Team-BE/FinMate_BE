using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class PurchaseCheckValidationReportTests(ITestOutputHelper output)
{
    private static readonly DateOnly Today = new(2026, 12, 4);
    private static readonly DateTimeOffset Now = new(Today.ToDateTime(new TimeOnly(9, 0)), VietnamTime.Offset);
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function238", typeof(PurchaseCheckValidationReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task CheckAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IForecastService> forecast = new();
        Mock<IUserRepository> users = new();
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        users.Setup(u => u.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("userExists") ? new User { Id = UserId } : null);
        PurchaseCheckService service = new(
            forecast.Object, Mock.Of<IFinancialAccountRepository>(), Mock.Of<IRecurringItemRepository>(), Mock.Of<IBudgetForecastService>(),
            Mock.Of<IGoalPlanningService>(), users.Object, Mock.Of<ICategoryRepository>(), config.Object, () => Now);
        int itemLength = (int)d.Input.GetProperty("itemLength").GetInt64();
        long? dateOffset = d.InputNullableLong("purchaseDayOffset");
        PurchaseCheckCommand command = new(
            UserId,
            d.Input.GetProperty("amountCents").GetInt64(),
            dateOffset is { } offset ? Today.AddDays((int)offset) : null,
            itemLength > 0 ? new string('x', itemLength) : null,
            null,
            null,
            (int?)d.InputNullableLong("horizonDays"));

        Func<Task<PurchaseCheckDto>> act = () => service.CheckAsync(command);

        if (d.ExpectedString("outcome") == "NotFoundException")
        {
            await act.Should().ThrowAsync<NotFoundException>();
        }
        else
        {
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(ForecastErrorCodes.PurchaseInvalid);
            users.Verify(u => u.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()), Times.Never);
        }

        forecast.Verify(f => f.GetCashflowAsync(It.IsAny<Guid>(), It.IsAny<Guid?>(), It.IsAny<DateOnly?>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
