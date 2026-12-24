using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Economics;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class SystemConfigSaveReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function406", typeof(SystemConfigSaveReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Save_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var repo = new Mock<ISystemConfigRepository>();
        var provider = new Mock<ISystemConfigProvider>();
        var audit = new Mock<IAuditLogService>();
        var scheduler = new Mock<IEconomicFeedScheduler>();
        var notify = new Mock<IOpsNotificationService>();
        var active = (int)d.Input.GetProperty("activeVersion").GetInt64();
        var before = new SystemConfigDocument { Maintenance = new MaintenanceSettings { Enabled = d.InputBool("wasMaintenance") } };
        repo.Setup(r => r.GetActiveAsync(SystemConfigNames.App, It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigVersion
        {
            Version = active, Name = SystemConfigNames.App, Content = JsonSerializer.Serialize(before, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
        });
        repo.Setup(r => r.TryActivateNextAsync(It.IsAny<SystemConfigVersion>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<SystemConfigVersion, int, CancellationToken>((next, expected, _) => next.Version = expected + 1)
            .ReturnsAsync((SystemConfigVersion _, int expected, CancellationToken _) => expected == active);

        var doc = new SystemConfigDocument
        {
            Maintenance = new MaintenanceSettings { Enabled = d.InputBool("maintenance") },
            EconomicFeeds = d.InputBool("invalid") ? new EconomicFeedsSettings { ScheduleDayOfMonth = 31 } : new EconomicFeedsSettings(),
        };
        var note = d.InputString("note");
        var expected = (int)d.Input.GetProperty("expectedVersion").GetInt64();
        var service = new SystemConfigService(repo.Object, provider.Object, new SystemConfigDocumentValidator(), audit.Object, scheduler.Object, notify.Object, NullLogger<SystemConfigService>.Instance);

        var act = () => service.SaveAsync(UserId, null, expected, doc, note);

        if (d.ExpectedString("outcome") == "Success")
        {
            var view = await act();
            view.Version.Should().Be((int)d.Expected.GetProperty("version").GetInt64());
            view.Note.Should().Be(note.Trim());
            provider.Verify(p => p.Invalidate(), Times.Once);
            scheduler.Verify(s => s.Apply(It.IsAny<EconomicFeedsSettings>()), Times.Once);
            audit.Verify(a => a.LogAsync(AuditEvents.AdminSystemConfigChanged, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
            notify.Verify(n => n.NotifyCapabilityAsync(OpsNotificationType.MaintenanceOn, It.IsAny<OpsCapability>(), It.IsAny<string>(), It.IsAny<string>(),
                It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CancellationToken>()),
                d.Expected.GetProperty("maintenanceNotice").GetBoolean() ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            provider.Verify(p => p.Invalidate(), Times.Never);
            scheduler.Verify(s => s.Apply(It.IsAny<EconomicFeedsSettings>()), Times.Never);
            audit.Verify(a => a.LogAsync(It.IsAny<string>(), It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
