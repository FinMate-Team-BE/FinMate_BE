using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class ForecastSettingsSetReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function232", typeof(ForecastSettingsSetReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SetAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IUserRepository> users = new();
        Mock<IFinancialAccountRepository> accounts = new();
        Mock<ISystemConfigProvider> config = new();
        User? user = d.InputBool("userExists") ? new User { Id = UserId, QuietHoursStartMinute = 60, QuietHoursEndMinute = 120 } : null;
        users.Setup(u => u.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        accounts.Setup(a => a.GetListByUserAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        ForecastSettingsService service = new(users.Object, accounts.Object, Mock.Of<ITransactionRepository>(), config.Object, Mock.Of<ICacheService>());
        UpdateForecastSettingsCommand command = new(
            UserId,
            d.InputNullableLong("reserveCents"),
            d.InputNullableLong("lowBalanceThresholdCents"),
            d.InputNullableString("quietHoursStart"),
            d.InputNullableString("quietHoursEnd"),
            d.InputBool("forecastAlertsEnabled"));

        Func<Task<ForecastSettingsDto>> act = () => service.SetAsync(command);
        string outcome = d.ExpectedString("outcome");
        if (outcome == "ValidationException")
        {
            await act.Should().ThrowAsync<ValidationException>();
            users.Verify(u => u.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        if (outcome == "NotFoundException")
        {
            await act.Should().ThrowAsync<NotFoundException>();
            return;
        }

        ForecastSettingsDto result = await act();
        result.ReserveCents.Should().Be(command.ReserveCents);
        result.LowBalanceThresholdCents.Should().Be(command.LowBalanceThresholdCents);
        result.QuietHoursStart.Should().Be(d.ExpectedString("quietStart") is { Length: > 0 } s ? s : null);
        result.QuietHoursEnd.Should().Be(d.ExpectedString("quietEnd") is { Length: > 0 } e ? e : null);
        result.ForecastAlertsEnabled.Should().Be(command.ForecastAlertsEnabled);
        user!.QuietHoursStartMinute.Should().Be(d.InputNullableLong("expectedStartMinute") is { } m ? (short?)m : null);
        users.Verify(u => u.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Once);
    }
}
