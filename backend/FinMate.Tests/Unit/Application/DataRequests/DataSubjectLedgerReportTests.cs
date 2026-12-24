using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.DataRequests;

public class DataSubjectLedgerReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> ErasureCases => UnitReportCaseData.Ids("Function432", typeof(DataSubjectLedgerReportTests).FullName!);
    public static IEnumerable<object[]> ExportCases => UnitReportCaseData.Ids("Function433", typeof(DataSubjectLedgerReportTests).FullName!);
    public static IEnumerable<object[]> RuleCases => UnitReportCaseData.Ids("Function434", typeof(DataSubjectLedgerReportTests).FullName!);

    private static (DataSubjectRequestLedger Ledger, Mock<IDataSubjectRequestRepository> Repo, DataRequestSettings Settings) Build(UnitReportCaseData d, DataSubjectRequestType type, DataSubjectRequest? existing)
    {
        var settings = new DataRequestSettings
        {
            ErasureSafetyDays = d.Input.TryGetProperty("safetyDays", out var s) ? (int)s.GetInt64() : 3,
            Deadlines = new DataRequestDeadlines
            {
                Erasure = new DeadlineRule { Days = d.Input.TryGetProperty("erasureDays", out var e) ? (int)e.GetInt64() : 20 },
                Access = new DeadlineRule { Days = d.Input.TryGetProperty("accessDays", out var a) ? (int)a.GetInt64() : 10 },
            },
        };
        var repo = new Mock<IDataSubjectRequestRepository>();
        repo.Setup(r => r.FindOpenAsync(OtherId, type, It.IsAny<CancellationToken>())).ReturnsAsync(existing);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(p => p.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(7, new SystemConfigDocument { DataRequests = settings }, null));
        return (new DataSubjectRequestLedger(repo.Object, config.Object), repo, settings);
    }

    private static DataSubjectRequest? Existing(string state, long dueDays) => state switch
    {
        "open" => new DataSubjectRequest { Id = EntityId, UserId = OtherId, CompleteDueAt = Now.AddDays(dueDays) },
        "linked" => new DataSubjectRequest { Id = EntityId, UserId = OtherId, CompleteDueAt = Now.AddDays(dueDays), DeletionRequestId = Guid.NewGuid(), ExportId = Guid.NewGuid() },
        _ => null,
    };

    [Theory, MemberData(nameof(ErasureCases))]
    public async Task RecordErasure_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var existing = Existing(d.InputString("existing"), d.Input.GetProperty("existingDueDays").GetInt64());
        var (ledger, repo, settings) = Build(d, DataSubjectRequestType.Erasure, existing);
        DataSubjectRequest? added = null;
        repo.Setup(r => r.Add(It.IsAny<DataSubjectRequest>())).Callback<DataSubjectRequest>(x => added = x);
        var deletion = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = OtherId };

        var due = await ledger.RecordErasureAsync(deletion, Now);

        switch (d.ExpectedString("path"))
        {
            case "new":
                added.Should().NotBeNull();
                added!.Type.Should().Be(DataSubjectRequestType.Erasure);
                added.Source.Should().Be(DataSubjectRequestSource.AppDeletion);
                added.DeletionRequestId.Should().Be(deletion.Id);
                due.Should().Be(LegalDeadlineCalculator.Due(Now, settings.Deadlines.Erasure, settings));
                deletion.ScheduledHardDeleteAt.Should().Be(due.AddDays(-settings.ErasureSafetyDays));
                repo.Verify(r => r.AddEvent(It.Is<DataSubjectRequestEvent>(e => e.Kind == DataSubjectRequestEventKind.Received)), Times.Once);
                break;
            default:
                added.Should().BeNull();
                existing!.DeletionRequestId.Should().Be(deletion.Id);
                due.Should().Be(existing.CompleteDueAt);
                deletion.ScheduledHardDeleteAt.Should().Be(Now.AddDays(d.Expected.GetProperty("hardDeleteDays").GetDouble()));
                repo.Verify(r => r.AddEvent(It.Is<DataSubjectRequestEvent>(e => e.Kind == DataSubjectRequestEventKind.Linked)), Times.Once);
                break;
        }
    }

    [Theory, MemberData(nameof(ExportCases))]
    public async Task RecordExport_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var existing = Existing(d.InputString("existing"), 5);
        var (ledger, repo, settings) = Build(d, DataSubjectRequestType.Access, existing);
        DataSubjectRequest? added = null;
        repo.Setup(r => r.Add(It.IsAny<DataSubjectRequest>())).Callback<DataSubjectRequest>(x => added = x);
        var export = new PersonalDataExport { Id = Guid.NewGuid(), UserId = OtherId, RequestedAt = Now };

        await ledger.RecordExportAsync(export);

        if (d.ExpectedString("path") == "new")
        {
            added!.Type.Should().Be(DataSubjectRequestType.Access);
            added.Source.Should().Be(DataSubjectRequestSource.AppExport);
            added.ExportId.Should().Be(export.Id);
            added.AcknowledgedAt.Should().Be(Now);
            added.CompleteDueAt.Should().Be(LegalDeadlineCalculator.Due(Now, settings.Deadlines.Access, settings));
            added.RuleSnapshot.Should().Contain("\"configVersion\":7");
        }
        else
        {
            added.Should().BeNull();
            existing!.ExportId.Should().Be(export.Id);
            existing.UpdatedAt.Should().Be(Now);
            repo.Verify(r => r.AddEvent(It.Is<DataSubjectRequestEvent>(e => e.Kind == DataSubjectRequestEventKind.Linked && e.RequestId == EntityId)), Times.Once);
        }
    }

    [Theory, MemberData(nameof(RuleCases))]
    public void RuleFor_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var deadlines = new DataRequestDeadlines
        {
            Access = new DeadlineRule { Days = 10 },
            Erasure = new DeadlineRule { Days = 20 },
            Other = new DeadlineRule { Days = 15, Unit = DeadlineUnits.WorkingDays },
        };

        var rule = DataRequestSchedule.RuleFor((DataSubjectRequestType)d.Input.GetProperty("type").GetInt64(), deadlines);

        rule.Days.Should().Be((int)d.Expected.GetProperty("days").GetInt64());
        rule.Unit.Should().Be(d.ExpectedString("unit"));
    }
}
