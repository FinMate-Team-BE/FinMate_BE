using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.ListenerHealth;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.ListenerHealth;

public class DataCoverageGetReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function292", typeof(DataCoverageGetReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task GetAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        var reader = new Mock<IListenerHealthReader>();
        reader.Setup(r => r.ReadAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<ListenerHealthSettings>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ListenerHealthSnapshot([], [], null));
        var repository = new Mock<IListenerHealthRepository>();
        repository.Setup(r => r.GetNotificationDayCountsAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<DateOnly>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Dictionary<Guid, int>());
        var service = new DataCoverageService(reader.Object, repository.Object, config.Object, Mock.Of<IFinancialAccountRepository>(), Mock.Of<ICacheService>());
        var days = (int)d.Input.GetProperty("days").GetInt64();

        var act = () => service.GetAsync(Guid.NewGuid(), days);

        if (d.ExpectedString("outcome") == "ValidationException")
        {
            await act.Should().ThrowAsync<FluentValidation.ValidationException>();
            reader.Verify(r => r.ReadAsync(It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<ListenerHealthSettings>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        var result = await act();
        result.WindowDays.Should().Be(days);
        result.Level.Should().Be(d.ExpectedString("level"));
        result.Accounts.Should().BeEmpty();
        result.Devices.Should().BeEmpty();
    }
}
