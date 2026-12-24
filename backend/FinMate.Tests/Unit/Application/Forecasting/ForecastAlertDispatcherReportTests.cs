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

public class ForecastAlertDispatcherReportTests(ITestOutputHelper output)
{
    private static readonly Guid UserId = Guid.Parse("11111111-1111-1111-1111-111111111111");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function226", typeof(ForecastAlertDispatcherReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task RaiseAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Mock<IForecastAlertRepository> alerts = new();
        Mock<IUserRepository> users = new();
        Mock<IPushNotificationService> push = new();
        Mock<ISystemConfigProvider> config = new();
        users.Setup(r => r.GetByIdAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("userExists") ? new User { Id = UserId } : null);
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        alerts.Setup(r => r.TryAddAsync(It.IsAny<ForecastAlert>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("insertWins"));
        DateTimeOffset now = new(Today.ToDateTime(new TimeOnly(10, 0)), VietnamTime.Offset);
        ForecastAlertDispatcher dispatcher = new(alerts.Object, users.Object, push.Object, config.Object, () => now);
        ForecastAlertRequest request = new(UserId, ForecastAlertKind.BillDue, d.InputString("dedupKey"), "Tiêu đề", "Nội dung", new Dictionary<string, string>(), false);

        ForecastAlert? alert = await dispatcher.RaiseAsync(request);

        alert.Should().BeNull();
        push.VerifyNoOtherCalls();
        alerts.Verify(r => r.TryAddAsync(It.IsAny<ForecastAlert>(), It.IsAny<CancellationToken>()), Times.Exactly(d.Expected.GetProperty("insertAttempts").GetInt32()));
    }
}
