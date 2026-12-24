using FinMate.Application.Budgets;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Budgets;

public class AlertThresholdSettingsReportTests(ITestOutputHelper output)
{
    private const string PersonalSource = "personal";

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function205", typeof(AlertThresholdSettingsReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SetPersonalAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        int t1 = d.Input.GetProperty("t1Pct").GetInt32();
        int t2 = d.Input.GetProperty("t2Pct").GetInt32();
        User? user = d.InputBool("userExists") ? new User { Id = userId } : null;
        Mock<IUserRepository> users = new();
        users.Setup(u => u.GetByIdAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(user);
        Mock<IAlertThresholdProvider> thresholds = new();
        thresholds.Setup(t => t.ResolveAsync(userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AlertThresholdResolution(new AlertThresholds(t1, t2), AlertThresholdSource.Personal));
        thresholds.Setup(t => t.GetSystemDefaultAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new AlertThresholds(70, 90));
        AlertThresholdSettingsService service = new(thresholds.Object, users.Object);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        Func<Task<AlertThresholdSettingsDto>> act = () => service.SetPersonalAsync(userId, t1, t2);
        string outcome = d.ExpectedString("outcome");
        if (outcome == nameof(BusinessRuleException))
        {
            (await act.Should().ThrowAsync<BusinessRuleException>()).Which.ErrorCode.Should().Be(FinanceErrorCodes.AlertThresholdInvalid);
            users.Verify(u => u.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        if (outcome == nameof(NotFoundException))
        {
            await act.Should().ThrowAsync<NotFoundException>();
            users.Verify(u => u.UpdateAsync(It.IsAny<User>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        AlertThresholdSettingsDto dto = await act();
        user!.NotificationPrefs.AlertT1Pct.Should().Be(t1);
        user.NotificationPrefs.AlertT2Pct.Should().Be(t2);
        user.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        users.Verify(u => u.UpdateAsync(user, It.IsAny<CancellationToken>()), Times.Once);
        dto.Should().Be(new AlertThresholdSettingsDto(t1, t2, PersonalSource, null, null, new ThresholdPair(t1, t2), new ThresholdPair(70, 90)));
    }
}
