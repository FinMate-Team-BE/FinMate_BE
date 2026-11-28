using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Monitoring;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.Persistence.Seed;

/// <param name="Created">Dòng sổ mới cho yêu cầu xoá đang chờ.</param>
/// <param name="Rescheduled">Yêu cầu bị đổi lịch xoá cứng.</param>
/// <param name="Unchanged">Yêu cầu giữ nguyên lịch.</param>
public sealed record DataRequestBackfillResult(int Created, int Rescheduled, int Unchanged);

/// <summary>
/// Phase 98 (D8, S8, câu 2 = (iii) với N = 7): mỗi yêu cầu xoá đang chờ chưa có dòng sổ được vào sổ, và lịch xoá cứng thành
/// <c>max(min(lịch cũ, hạn mới − dự phòng), cuối ngày VN của (hôm nay + 7))</c>, hạn mới tính bằng <see cref="LegalDeadlineCalculator"/>.
/// Chạy lúc khởi động, không trong migration EF (migration không đọc được dòng dữ liệu). Chỉ đụng yêu cầu chưa có dòng sổ nên chạy lại không dời lịch lần nữa;
/// hai máy khởi động cùng lúc xếp hàng sau <c>pg_advisory_xact_lock</c>.
/// </summary>
public static class DataRequestBackfill
{
    /// <summary>Khoá advisory riêng của bước này (số bất kỳ, cố định).</summary>
    private const long AdvisoryLockKey = 98_000_001;

    public const int FloorDays = 7;

    public static async Task<DataRequestBackfillResult> RunAsync(FinMateDbContext db, DataRequestSettings settings, int configVersion, DateTimeOffset now,
        CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({AdvisoryLockKey})", ct);

        var pending = await db.DataDeletionRequests
            .Where(d => d.Status == DataDeletionStatus.Pending && !db.DataSubjectRequests.Any(r => r.DeletionRequestId == d.Id))
            .ToListAsync(ct);
        if (pending.Count == 0)
        {
            await transaction.CommitAsync(ct);
            return new DataRequestBackfillResult(0, 0, 0);
        }

        var floor = LegalDeadlineCalculator.EndOfDay(VietnamTime.DateOf(now).AddDays(FloorDays));
        var rule = settings.Deadlines.Erasure;
        var rescheduled = 0;
        foreach (var deletion in pending)
        {
            var completeDue = LegalDeadlineCalculator.Due(deletion.RequestedAt, rule, settings);
            var schedule = NewSchedule(deletion.ScheduledHardDeleteAt, DataRequestSchedule.HardDeleteAt(completeDue, settings), floor);
            var request = NewRequest(deletion, completeDue, rule, configVersion, now);
            db.DataSubjectRequests.Add(request);
            db.DataSubjectRequestEvents.Add(Event(request.Id, DataSubjectRequestEventKind.Received, now, new { deletionRequestId = deletion.Id }));
            if (schedule != deletion.ScheduledHardDeleteAt)
            {
                db.DataSubjectRequestEvents.Add(Event(request.Id, DataSubjectRequestEventKind.Rescheduled, now,
                    new { from = deletion.ScheduledHardDeleteAt, to = schedule }));
                deletion.ScheduledHardDeleteAt = schedule;
                rescheduled++;
            }
        }

        var result = new DataRequestBackfillResult(pending.Count, rescheduled, pending.Count - rescheduled);
        db.AuditLogs.Add(new AuditLog
        {
            Id = Guid.NewGuid(),
            EventType = AuditEvents.DataRequestBackfilled,
            Metadata = JsonSerializer.Serialize(new { created = result.Created, rescheduled = result.Rescheduled, unchanged = result.Unchanged }),
            CreatedAt = now,
        });
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    /// <summary>(iii): không trễ hơn lịch cũ, không trễ hơn hạn mới trừ dự phòng, nhưng không sớm hơn mốc sàn.</summary>
    public static DateTimeOffset NewSchedule(DateTimeOffset oldSchedule, DateTimeOffset newSchedule, DateTimeOffset floor)
    {
        var earlier = oldSchedule < newSchedule ? oldSchedule : newSchedule;
        return earlier > floor ? earlier : floor;
    }

    private static DataSubjectRequest NewRequest(DataDeletionRequest deletion, DateTimeOffset completeDue, DeadlineRule rule, int configVersion, DateTimeOffset now)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = deletion.UserId,
            Type = DataSubjectRequestType.Erasure,
            Source = DataSubjectRequestSource.Backfill,
            Status = DataSubjectRequestStatus.Open,
            ReceivedAt = deletion.RequestedAt,
            AcknowledgedAt = deletion.RequestedAt,
            CompleteDueAt = completeDue,
            RuleSnapshot = DataRequestSchedule.Snapshot(DataSubjectRequestType.Erasure, rule, null, configVersion),
            DeletionRequestId = deletion.Id,
            CreatedAt = now,
            UpdatedAt = now,
        };

    private static DataSubjectRequestEvent Event(Guid requestId, DataSubjectRequestEventKind kind, DateTimeOffset at, object detail)
        => new() { Id = Guid.NewGuid(), RequestId = requestId, Kind = kind, At = at, Detail = JsonSerializer.Serialize(detail) };
}

/// <summary>
/// S8: gọi <see cref="DataRequestBackfill"/> lúc khởi động. Lỗi không chặn app: log Error (chỉ loại lỗi) và mở sự cố High.
/// Backfill và sự cố dùng hai scope DI khác nhau: scope backfill hỏng còn giữ các thay đổi lỗi trong change tracker, ghi sự cố qua nó thì EF lưu lại
/// cả những thay đổi đó và lỗi tiếp (review PR #43).
/// </summary>
public static class DataRequestBackfillRunner
{
    public const string IncidentFingerprint = "data_requests:backfill";

    public static async Task RunAsync(IServiceScopeFactory scopes, ILogger logger, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        try
        {
            using var scope = scopes.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var config = scope.ServiceProvider.GetRequiredService<ISystemConfigProvider>();
            var snapshot = await config.GetAsync(ct);
            config.Invalidate();
            var result = await DataRequestBackfill.RunAsync(db, snapshot.Document.DataRequests, snapshot.Version, now, ct);
            logger.LogInformation("DSAR backfill: {Created} rows created, {Rescheduled} hard-delete dates changed, {Unchanged} unchanged",
                result.Created, result.Rescheduled, result.Unchanged);
        }
        catch (Exception ex)
        {
            logger.LogError("DSAR backfill failed: {ExceptionType}", ex.GetType().Name);
            await RaiseIncidentAsync(scopes, logger, now, ct);
        }
    }

    /// <summary>Scope mới, sạch. Ghi sự cố cũng lỗi thì chỉ log Error; vẫn không chặn khởi động.</summary>
    private static async Task RaiseIncidentAsync(IServiceScopeFactory scopes, ILogger logger, DateTimeOffset now, CancellationToken ct)
    {
        try
        {
            using var scope = scopes.CreateScope();
            await scope.ServiceProvider.GetRequiredService<IIncidentService>().RaiseAsync(new IncidentSignal(IncidentFingerprint, IncidentSource.Job,
                MonitoredServices.DataRequests.Key, IncidentSeverity.High, "Chưa vào sổ được các yêu cầu xoá đang chờ", null), 1, now, ct);
        }
        catch (Exception ex)
        {
            logger.LogError("Could not raise the DSAR backfill incident: {ExceptionType}", ex.GetType().Name);
        }
    }
}
