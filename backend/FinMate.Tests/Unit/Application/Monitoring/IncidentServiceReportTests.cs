using FinMate.Application.Common.Interfaces;
using FinMate.Application.Monitoring;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Monitoring;

public class IncidentServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> RaiseCases => UnitReportCaseData.Ids("Function446", typeof(IncidentServiceReportTests).FullName!);
    public static IEnumerable<object[]> ResolveCases => UnitReportCaseData.Ids("Function447", typeof(IncidentServiceReportTests).FullName!);

    private const string Fingerprint = "provider:sepay";

    private static OpsIncident? Existing(string state) => state switch
    {
        "none" => null,
        _ => new OpsIncident
        {
            Id = EntityId, Fingerprint = Fingerprint, Severity = IncidentSeverity.Normal,
            Status = Enum.Parse<IncidentStatus>(state), OccurrenceCount = 4, TechnicalDetail = "old detail",
            FirstSeenAt = Now.AddHours(-2), LastSeenAt = Now.AddHours(-1), LastNotifiedAt = Now.AddHours(-1),
        },
    };

    [Theory, MemberData(nameof(RaiseCases))]
    public async Task Raise_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var repo = new Mock<IMonitoringRepository>();
        var existing = Existing(d.InputString("existing"));
        var raced = Existing(d.InputString("racedWith"));
        repo.SetupSequence(r => r.GetActiveByFingerprintAsync(Fingerprint, It.IsAny<CancellationToken>())).ReturnsAsync(existing).ReturnsAsync(raced);
        OpsIncident? added = null;
        repo.Setup(r => r.TryAddIncidentAsync(It.IsAny<OpsIncident>(), It.IsAny<CancellationToken>()))
            .Callback<OpsIncident, CancellationToken>((i, _) => added = i).ReturnsAsync(d.InputBool("addWins"));
        var detail = d.InputString("detail");
        var signal = new IncidentSignal(Fingerprint, IncidentSource.Provider, "sepay", Enum.Parse<IncidentSeverity>(d.InputString("severity")), "SePay down", detail == "null" ? null : detail);

        await new IncidentService(repo.Object).RaiseAsync(signal, (int)d.Input.GetProperty("occurrences").GetInt64(), Now);

        var path = d.ExpectedString("path");
        if (path == "created")
        {
            added!.Status.Should().Be(IncidentStatus.Open);
            added.OccurrenceCount.Should().Be((int)d.Input.GetProperty("occurrences").GetInt64());
            added.FirstSeenAt.Should().Be(Now);
            repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        if (path == "dropped")
        {
            repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }

        var row = existing ?? raced!;
        row.OccurrenceCount.Should().Be((int)d.Expected.GetProperty("count").GetInt64());
        row.LastSeenAt.Should().Be(Now);
        row.Severity.ToString().Should().Be(d.ExpectedString("severity"));
        row.Status.ToString().Should().Be(d.ExpectedString("status"));
        row.TechnicalDetail.Should().Be(d.ExpectedString("technicalDetail"));
        if (d.Expected.GetProperty("renotify").GetBoolean()) { row.LastNotifiedAt.Should().BeNull(); } else { row.LastNotifiedAt.Should().NotBeNull(); }
        repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(ResolveCases))]
    public async Task Resolve_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var repo = new Mock<IMonitoringRepository>();
        var existing = Existing(d.InputString("existing"));
        repo.Setup(r => r.GetActiveByFingerprintAsync(Fingerprint, It.IsAny<CancellationToken>())).ReturnsAsync(existing);

        await new IncidentService(repo.Object).ResolveAsync(Fingerprint, Now);

        if (existing is null)
        {
            repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
        else
        {
            existing.Status.Should().Be(IncidentStatus.Resolved);
            existing.ResolvedAt.Should().Be(Now);
            repo.Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        }
    }
}
