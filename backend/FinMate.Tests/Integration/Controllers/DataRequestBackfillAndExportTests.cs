using System.Net;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.DataExport;
using FinMate.Application.DataRequests;
using FinMate.Application.Monitoring;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FinMate.Infrastructure.Persistence.Seed;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moq;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Phase 98: backfill (iii) lúc khởi động (D8, S8), đường xuất gói (D9, S5) và sự cố xoá cứng bị kẹt (D15, S6).</summary>
[Collection("Integration")]
public class DataRequestBackfillAndExportTests : IClassFixture<DataExportApiFactory>
{
    private readonly DataExportApiFactory _factory;
    private readonly HttpClient _client;
    private readonly DataRequestTestKit _kit;

    public DataRequestBackfillAndExportTests(DataExportApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _kit = new DataRequestTestKit(factory, _client);
        factory.Agent.Setup(a => a.GetMemoryAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
    }

    private static DateTimeOffset Vn(int y, int m, int d, int h = 10) => new(y, m, d, h, 0, 0, TimeSpan.FromHours(7));

    /// <summary>Yêu cầu xoá "từ trước Phase 98": có trong data_deletion_requests, chưa có dòng sổ, lịch 30 ngày.</summary>
    private async Task<DataDeletionRequest> LegacyPendingAsync(DateTimeOffset requestedAt)
    {
        var customer = await _kit.AccountAsync(UserRole.User, u => u.DeletedAt = requestedAt);
        var deletion = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = customer.Id, RequestedAt = requestedAt, ScheduledHardDeleteAt = requestedAt.AddDays(30) };
        await _kit.InDbAsync(async db =>
        {
            db.DataDeletionRequests.Add(deletion);
            return await db.SaveChangesAsync();
        });
        return deletion;
    }

    private async Task<DataRequestBackfillResult> BackfillAsync(DateTimeOffset now)
    {
        using var scope = _factory.Services.CreateScope();
        return await DataRequestBackfill.RunAsync(scope.ServiceProvider.GetRequiredService<FinMateDbContext>(), new DataRequestSettings(), 0, now);
    }

    [Fact]
    public async Task Backfill_AppliesOptionIii_AndDoesNothingTheSecondTime()
    {
        var deploy = Vn(2026, 12, 3, 9);
        var floor = LegalDeadlineCalculator.EndOfDay(new DateOnly(2026, 12, 10));
        var twoDays = await LegacyPendingAsync(Vn(2026, 12, 1));
        var fifteenDays = await LegacyPendingAsync(Vn(2026, 11, 18));
        var twentyEightDays = await LegacyPendingAsync(Vn(2026, 11, 5));

        var first = await BackfillAsync(deploy);

        first.Created.Should().BeGreaterThanOrEqualTo(3);
        (await ScheduleOf(twoDays.Id)).Should().Be(LegalDeadlineCalculator.EndOfDay(new DateOnly(2026, 12, 21)).AddDays(-3), "hạn mới − 3 sớm hơn lịch cũ");
        (await ScheduleOf(fifteenDays.Id)).Should().Be(floor, "hạn mới − 3 (5/12) sớm hơn mốc sàn deploy + 7");
        (await ScheduleOf(twentyEightDays.Id)).Should().Be(floor);

        var overdue = await _kit.LedgerForDeletionAsync(twentyEightDays.Id);
        overdue.Source.Should().Be(DataSubjectRequestSource.Backfill);
        overdue.ReceivedAt.Should().Be(twentyEightDays.RequestedAt);
        overdue.CompleteDueAt.Should().Be(LegalDeadlineCalculator.EndOfDay(new DateOnly(2026, 11, 25)), "đã quá hạn: hiện quá hạn ngay (chấp nhận, ghi runbook)");
        (await _kit.InDbAsync(db => db.DataSubjectRequestEvents.CountAsync(e => e.RequestId == overdue.Id && e.Kind == DataSubjectRequestEventKind.Rescheduled))).Should().Be(1);
        (await _kit.InDbAsync(db => db.AuditLogs.CountAsync(a => a.EventType == AuditEvents.DataRequestBackfilled && a.CreatedAt == deploy))).Should().Be(1);

        var second = await BackfillAsync(deploy.AddDays(1));
        second.Should().Be(new DataRequestBackfillResult(0, 0, 0));
        (await ScheduleOf(fifteenDays.Id)).Should().Be(floor, "chạy lại không dời lịch lần nữa");
    }

    [Fact]
    public async Task TwoBackfillsAtOnce_CreateOneSetOfRows()
    {
        var deletions = new List<DataDeletionRequest>();
        for (var i = 0; i < 5; i++)
        {
            deletions.Add(await LegacyPendingAsync(DateTimeOffset.UtcNow.AddDays(-i)));
        }

        await Task.WhenAll(BackfillAsync(DateTimeOffset.UtcNow), BackfillAsync(DateTimeOffset.UtcNow));

        var ids = deletions.Select(d => d.Id).ToList();
        (await _kit.InDbAsync(db => db.DataSubjectRequests.CountAsync(r => r.DeletionRequestId != null && ids.Contains(r.DeletionRequestId.Value)))).Should().Be(5);
    }

    [Fact]
    public async Task ABackfillThatKeepsFailing_StillRaisesTheIncident_CreatesNoRows_AndDoesNotThrow()
    {
        // Review PR #43 (2): sự cố phải được lưu ở scope khác, không cùng scope đang giữ các thay đổi lỗi.
        var deletion = await LegacyPendingAsync(DateTimeOffset.UtcNow.AddDays(-3));
        var trigger = $"dsar_fail_bf_{Guid.NewGuid():N}";
        await _kit.InDbAsync(db => db.Database.ExecuteSqlRawAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture,
            "CREATE FUNCTION {0}() RETURNS trigger AS $$ BEGIN IF NEW.user_id = '{1}' THEN RAISE EXCEPTION 'simulated backfill failure'; END IF; RETURN NEW; END $$ LANGUAGE plpgsql; "
            + "CREATE TRIGGER {0} BEFORE INSERT ON data_subject_requests FOR EACH ROW EXECUTE FUNCTION {0}();", trigger, deletion.UserId)));
        try
        {
            var run = () => RunBackfillRunnerAsync();
            await run.Should().NotThrowAsync("lỗi backfill không chặn khởi động");
        }
        finally
        {
            await _kit.InDbAsync(db => db.Database.ExecuteSqlRawAsync(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "DROP TRIGGER {0} ON data_subject_requests; DROP FUNCTION {0}();", trigger)));
        }

        var incident = await _kit.InDbAsync(db => db.OpsIncidents.AsNoTracking()
            .SingleOrDefaultAsync(i => i.Fingerprint == DataRequestBackfillRunner.IncidentFingerprint && i.ResolvedAt == null));
        incident.Should().NotBeNull("sự cố phải được lưu dù scope backfill đang hỏng");
        incident!.Severity.Should().Be(IncidentSeverity.High);
        (await _kit.InDbAsync(db => db.DataSubjectRequests.AnyAsync(r => r.DeletionRequestId == deletion.Id))).Should().BeFalse();
    }

    private Task RunBackfillRunnerAsync()
        => DataRequestBackfillRunner.RunAsync(_factory.Services.GetRequiredService<IServiceScopeFactory>(), Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance);

    [Fact]
    public async Task AFullExport_OpensAnAccessRow_ThatClosesWhenThePackageIsReady_ButTheCsvDoesNot()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();
        (await api.SendAsync(HttpMethod.Get, "/api/v1/exports/transactions.csv")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await OpenAccessRowsAsync(api.UserId)).Should().Be(0, "S5: CSV không vào sổ");

        var exportId = await api.RequestExportAsync(_factory);
        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.ExportId == exportId));
        row.Type.Should().Be(DataSubjectRequestType.Access);
        row.Source.Should().Be(DataSubjectRequestSource.AppExport);
        row.AcknowledgedAt.Should().Be(row.ReceivedAt);
        row.CompleteDueAt.Should().Be(LegalDeadlineCalculator.EndOfDay(VietnamTime.DateOf(row.ReceivedAt).AddDays(10)));

        await _factory.RunJobAsync(exportId);

        var readyAt = await _kit.InDbAsync(db => db.PersonalDataExports.Where(e => e.Id == exportId).Select(e => e.ReadyAt).SingleAsync());
        var closed = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == row.Id));
        closed.Status.Should().Be(DataSubjectRequestStatus.Completed);
        closed.Outcome.Should().Be(DataSubjectRequestOutcome.Fulfilled);
        closed.CompletedAt.Should().Be(readyAt);
    }

    [Fact]
    public async Task AFailedExport_KeepsTheRowOpen_AndARetryIsLinkedToTheSameRow()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();
        var first = await api.RequestExportAsync(_factory);
        await api.SetStatusAsync(first, PersonalDataExportStatus.Failed, DataExportFailureCodes.InternalError, counts: false);
        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.ExportId == first));

        var second = await api.RequestExportAsync(_factory);

        var linked = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == row.Id));
        linked.Status.Should().Be(DataSubjectRequestStatus.Open);
        linked.ExportId.Should().Be(second);
        linked.ReceivedAt.Should().Be(row.ReceivedAt, "hạn tính từ lần yêu cầu đầu");
        (await OpenAccessRowsAsync(api.UserId)).Should().Be(1);
    }

    [Fact]
    public async Task AStuckHardDelete_RaisesAHighIncident_AfterTheFirstFailedRun_AndResolvesWhenDone()
    {
        var deletion = await LegacyPendingAsync(DateTimeOffset.UtcNow.AddDays(-25));
        await _kit.InDbAsync(async db =>
        {
            (await db.DataDeletionRequests.SingleAsync(d => d.Id == deletion.Id)).ScheduledHardDeleteAt = DataDeletionRunClock.LastRunMark(DateTimeOffset.UtcNow).AddHours(-1);
            return await db.SaveChangesAsync();
        });

        await RunMonitorAsync();
        var incident = await _kit.InDbAsync(db => db.OpsIncidents.AsNoTracking().SingleAsync(i => i.Fingerprint == DataDeletionMonitorSource.Fingerprint && i.ResolvedAt == null));
        incident.Severity.Should().Be(IncidentSeverity.High);
        incident.Title.Should().NotContain(deletion.UserId.ToString());

        await _kit.InDbAsync(db => db.DataDeletionRequests.Where(d => d.Id == deletion.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.Status, DataDeletionStatus.Cancelled).SetProperty(d => d.ProcessedAt, DateTimeOffset.UtcNow)));
        await RunMonitorAsync();
        (await _kit.InDbAsync(db => db.OpsIncidents.AnyAsync(i => i.Fingerprint == DataDeletionMonitorSource.Fingerprint && i.ResolvedAt == null))).Should().BeFalse();
    }

    private async Task RunMonitorAsync()
    {
        using var scope = _factory.Services.CreateScope();
        var source = scope.ServiceProvider.GetServices<IMonitorSource>().OfType<DataDeletionMonitorSource>().Single();
        await source.RunAsync(new MonitoringSettings(), DateTimeOffset.UtcNow);
    }

    private Task<DateTimeOffset> ScheduleOf(Guid deletionId)
        => _kit.InDbAsync(db => db.DataDeletionRequests.Where(d => d.Id == deletionId).Select(d => d.ScheduledHardDeleteAt).SingleAsync());

    private Task<int> OpenAccessRowsAsync(Guid userId)
        => _kit.InDbAsync(db => db.DataSubjectRequests.CountAsync(r => r.UserId == userId && r.Type == DataSubjectRequestType.Access && r.Status == DataSubjectRequestStatus.Open));
}
