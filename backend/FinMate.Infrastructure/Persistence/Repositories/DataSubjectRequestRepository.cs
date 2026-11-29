using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence.Configurations;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Infrastructure.Persistence.Repositories;

public sealed class DataSubjectRequestRepository(FinMateDbContext db) : IDataSubjectRequestRepository
{
    public void Add(DataSubjectRequest request) => db.DataSubjectRequests.Add(request);

    public void AddEvent(DataSubjectRequestEvent evt) => db.DataSubjectRequestEvents.Add(evt);

    /// <summary>Tên chỉ mục duy nhất một phần "một dòng mở nguồn ticket mỗi khách" (Issue 8).</summary>
    public const string OpenTicketRowIndex = "ux_data_subject_requests_user_open_ticket";

    public bool IsDuplicateOpenTicketRow(Exception exception)
        => exception is DbUpdateException { InnerException: Npgsql.PostgresException { SqlState: Npgsql.PostgresErrorCodes.UniqueViolation, ConstraintName: OpenTicketRowIndex } };

    public void DiscardPending(Guid requestId)
    {
        foreach (var entry in db.ChangeTracker.Entries<DataSubjectRequestEvent>().Where(e => e.Entity.RequestId == requestId && e.State == EntityState.Added).ToList())
        {
            entry.State = EntityState.Detached;
        }

        foreach (var entry in db.ChangeTracker.Entries<DataSubjectRequest>().Where(e => e.Entity.Id == requestId && e.State == EntityState.Added).ToList())
        {
            entry.State = EntityState.Detached;
        }
    }

    public Task<DataSubjectRequest?> FindOpenAsync(Guid userId, DataSubjectRequestType type, CancellationToken ct = default)
        => db.DataSubjectRequests
            .Where(r => r.UserId == userId && r.Type == type && r.Status == DataSubjectRequestStatus.Open)
            .OrderBy(r => r.ReceivedAt)
            .FirstOrDefaultAsync(ct);

    public Task<DataSubjectRequest?> GetByDeletionRequestAsync(Guid deletionRequestId, CancellationToken ct = default)
        => db.DataSubjectRequests.FirstOrDefaultAsync(r => r.DeletionRequestId == deletionRequestId, ct);

    public Task<DataSubjectRequest?> GetAsync(Guid id, CancellationToken ct = default)
        => db.DataSubjectRequests.FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<DataSubjectRequest?> FindOpenFromTicketAsync(Guid userId, CancellationToken ct = default)
        => db.DataSubjectRequests
            .Where(r => r.UserId == userId && r.Source == DataSubjectRequestSource.Ticket && r.Status == DataSubjectRequestStatus.Open)
            .OrderBy(r => r.ReceivedAt)
            .FirstOrDefaultAsync(ct);

    public async Task<bool> HasLinkedTicketAsync(Guid requestId, Guid ticketId, CancellationToken ct = default)
    {
        var linked = GroupColumns.SnakeCase(nameof(DataSubjectRequestEventKind.Linked));
        var ticket = ticketId.ToString();
        return await db.Database.SqlQuery<int>($"""
            SELECT 1 AS "Value" FROM data_subject_request_events
            WHERE request_id = {requestId} AND kind = {linked} AND detail ->> 'ticketId' = {ticket}
            LIMIT 1
            """).AnyAsync(ct);
    }

    public async Task<IReadOnlyList<DataSubjectRequest>> ListOpenForTicketAsync(Guid ticketId, CancellationToken ct = default)
        => await db.DataSubjectRequests.AsNoTracking()
            .Where(r => r.TicketId == ticketId && r.Status == DataSubjectRequestStatus.Open)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<DataSubjectRequest>> ListAwaitingAcknowledgementForTicketAsync(Guid ticketId, CancellationToken ct = default)
        => await db.DataSubjectRequests
            .Where(r => r.TicketId == ticketId && r.Status == DataSubjectRequestStatus.Open && r.AckDueAt != null && r.AcknowledgedAt == null)
            .ToListAsync(ct);

    public async Task<IReadOnlyList<DataSubjectRequest>> ListNeedingAlertsAsync(DateTimeOffset dueSoonUntil, CancellationToken ct = default)
        => await db.DataSubjectRequests.AsNoTracking()
            .Where(r => r.Status == DataSubjectRequestStatus.Open
                && ((r.CompleteDueAt <= dueSoonUntil && r.CompleteOverdueNotifiedAt == null)
                    || (r.AckDueAt != null && r.AcknowledgedAt == null && r.AckDueAt <= dueSoonUntil && r.AckOverdueNotifiedAt == null)))
            .OrderBy(r => r.CompleteDueAt)
            .ToListAsync(ct);

    public async Task<bool> TryLeaseAlertsAsync(Guid requestId, DateTimeOffset now, DateTimeOffset until, CancellationToken ct = default)
        => await db.DataSubjectRequests
            .Where(r => r.Id == requestId && r.Status == DataSubjectRequestStatus.Open && (r.AlertLeaseUntil == null || r.AlertLeaseUntil < now))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AlertLeaseUntil, until), ct) > 0;

    public Task<DataSubjectRequest?> GetUntrackedAsync(Guid requestId, CancellationToken ct = default)
        => db.DataSubjectRequests.AsNoTracking().FirstOrDefaultAsync(r => r.Id == requestId, ct);

    public Task MarkAlertSentAsync(Guid requestId, DataRequestAlertSlot slot, DateTimeOffset now, CancellationToken ct = default)
    {
        var row = db.DataSubjectRequests.Where(r => r.Id == requestId);
        return slot switch
        {
            DataRequestAlertSlot.AckDueSoon => row.Where(r => r.AckDueSoonNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.AckDueSoonNotifiedAt, now), ct),
            DataRequestAlertSlot.AckOverdue => row.Where(r => r.AckOverdueNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.AckOverdueNotifiedAt, now).SetProperty(r => r.AckDueSoonNotifiedAt, r => r.AckDueSoonNotifiedAt ?? now), ct),
            DataRequestAlertSlot.CompleteDueSoon => row.Where(r => r.CompleteDueSoonNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.CompleteDueSoonNotifiedAt, now), ct),
            _ => row.Where(r => r.CompleteOverdueNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.CompleteOverdueNotifiedAt, now).SetProperty(r => r.CompleteDueSoonNotifiedAt, r => r.CompleteDueSoonNotifiedAt ?? now), ct),
        };
    }

    public Task ReleaseAlertLeaseAsync(Guid requestId, CancellationToken ct = default)
        => db.DataSubjectRequests.Where(r => r.Id == requestId)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AlertLeaseUntil, (DateTimeOffset?)null), ct);

    public async Task<IReadOnlyList<DataRequestStaffRecipient>> ListStaffRecipientsAsync(IReadOnlyCollection<UserRole> roles, CancellationToken ct = default)
        => await db.Users.AsNoTracking()
            .Where(u => !u.IsLocked && u.RoleAssignment != null && roles.Contains(u.RoleAssignment.RoleId))
            .Select(u => new DataRequestStaffRecipient(u.Id, u.Email, u.RoleAssignment!.RoleId))
            .ToListAsync(ct);

    public async Task<IReadOnlyList<DataSubjectRequest>> ListForCustomerAsync(Guid userId, CancellationToken ct = default)
        => await db.DataSubjectRequests.AsNoTracking().Where(r => r.UserId == userId).OrderByDescending(r => r.ReceivedAt).ThenByDescending(r => r.Id).ToListAsync(ct);

    public Task SaveChangesAsync(CancellationToken ct = default) => db.SaveChangesAsync(ct);

    public async Task<IReadOnlyList<DataSubjectRequestRow>> ListAsync(DataSubjectRequestListFilter filter, CancellationToken ct = default)
    {
        var query = db.DataSubjectRequests.AsNoTracking().AsQueryable();
        query = filter.Status switch
        {
            DataRequestQueryValues.StatusClosed => query.Where(r => r.Status != DataSubjectRequestStatus.Open),
            DataRequestQueryValues.StatusAll => query,
            _ => query.Where(r => r.Status == DataSubjectRequestStatus.Open),
        };
        if (filter.Type is { } type)
        {
            query = query.Where(r => r.Type == type);
        }

        query = filter.Assignee switch
        {
            null => query,
            DataRequestQueryValues.AssigneeMe => query.Where(r => r.AssigneeUserId == filter.ActorId),
            DataRequestQueryValues.AssigneeNone => query.Where(r => r.AssigneeUserId == null),
            var id when Guid.TryParse(id, out var assignee) => query.Where(r => r.AssigneeUserId == assignee),
            _ => query.Where(_ => false),
        };

        var soon = filter.Now.AddHours(filter.DueSoonHours);
        if (filter.Due == DataRequestQueryValues.DueOverdue)
        {
            query = query.Where(r => r.Status == DataSubjectRequestStatus.Open
                && (r.CompleteDueAt < filter.Now || (r.AckDueAt != null && r.AcknowledgedAt == null && r.AckDueAt < filter.Now)));
        }
        else if (filter.Due == DataRequestQueryValues.DueSoon)
        {
            query = query.Where(r => r.Status == DataSubjectRequestStatus.Open
                && !(r.CompleteDueAt < filter.Now || (r.AckDueAt != null && r.AcknowledgedAt == null && r.AckDueAt < filter.Now))
                && (r.CompleteDueAt <= soon || (r.AckDueAt != null && r.AcknowledgedAt == null && r.AckDueAt <= soon)));
        }

        if (filter.CursorDue is { } cursorDue && filter.CursorId is { } cursorId)
        {
            query = query.Where(r => r.CompleteDueAt > cursorDue || (r.CompleteDueAt == cursorDue && r.Id.CompareTo(cursorId) > 0));
        }

        return await Project(query.OrderBy(r => r.CompleteDueAt).ThenBy(r => r.Id).Take(filter.Limit)).ToListAsync(ct);
    }

    public Task<DataSubjectRequestRow?> GetRowAsync(Guid id, CancellationToken ct = default)
        => Project(db.DataSubjectRequests.AsNoTracking().Where(r => r.Id == id)).FirstOrDefaultAsync(ct);

    public async Task<IReadOnlyList<DataSubjectRequestEvent>> GetEventsAsync(Guid requestId, CancellationToken ct = default)
        => await db.DataSubjectRequestEvents.AsNoTracking().Where(e => e.RequestId == requestId).OrderBy(e => e.At).ThenBy(e => e.Id).ToListAsync(ct);

    public async Task<CountedAuditResult> TryCountedAuditAsync(Guid actorId, string auditEvent, DateTimeOffset since, int limit, Func<Task> writeAudit, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lockKey = $"{auditEvent}:{actorId:N}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var counted = db.AuditLogs.Where(a => a.UserId == actorId && a.EventType == auditEvent && a.CreatedAt > since);
        if (await counted.CountAsync(ct) >= limit)
        {
            var oldest = await counted.MinAsync(a => (DateTimeOffset?)a.CreatedAt, ct);
            await transaction.RollbackAsync(ct);
            return new CountedAuditResult(false, oldest);
        }

        await writeAudit();
        await transaction.CommitAsync(ct);
        return new CountedAuditResult(true, null);
    }

    public async Task<CountedAuditResult> TrySaveStaffCreatedAsync(Guid actorId, DateTimeOffset since, int limit, CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var lockKey = $"dsar-staff-create:{actorId:N}";
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 0))", ct);
        var created = db.DataSubjectRequests.AsNoTracking().Where(r => r.CreatedByUserId == actorId && r.CreatedAt > since);
        if (await created.CountAsync(ct) >= limit)
        {
            var oldest = await created.MinAsync(r => (DateTimeOffset?)r.CreatedAt, ct);
            await transaction.RollbackAsync(ct);
            return new CountedAuditResult(false, oldest);
        }

        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new CountedAuditResult(true, null);
    }

    public Task<DataRequestCustomer?> FindCustomerByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return AsCustomers(Customers().Where(u => u.Email.ToLower() == normalized)).FirstOrDefaultAsync(ct);
    }

    public Task<DataRequestCustomer?> FindCustomerAsync(Guid userId, CancellationToken ct = default)
        => AsCustomers(Customers().Where(u => u.Id == userId)).FirstOrDefaultAsync(ct);

    public async Task<DataRequestLinkState> GetLinkStateAsync(DataSubjectRequest request, CancellationToken ct = default)
    {
        if (request.DeletionRequestId is { } deletionId
            && await db.DataDeletionRequests.AsNoTracking().AnyAsync(d => d.Id == deletionId && d.Status == DataDeletionStatus.Pending, ct))
        {
            return DataRequestLinkState.InProgress;
        }

        if (request.ExportId is not { } exportId
            || await db.PersonalDataExports.AsNoTracking().Where(e => e.Id == exportId).Select(e => new { e.Status, e.ReadyAt }).FirstOrDefaultAsync(ct) is not { } export)
        {
            return DataRequestLinkState.None;
        }

        return export.Status switch
        {
            PersonalDataExportStatus.Pending or PersonalDataExportStatus.Running => DataRequestLinkState.InProgress,
            PersonalDataExportStatus.Failed => DataRequestLinkState.ExportFailed,
            PersonalDataExportStatus.Expired when export.ReadyAt is null => DataRequestLinkState.ExportFailed,
            _ => DataRequestLinkState.None,
        };
    }

    public Task<DateTimeOffset?> GetScheduledHardDeleteAtAsync(Guid deletionRequestId, CancellationToken ct = default)
        => db.DataDeletionRequests.AsNoTracking().Where(d => d.Id == deletionRequestId).Select(d => (DateTimeOffset?)d.ScheduledHardDeleteAt).FirstOrDefaultAsync(ct);

    /// <summary>Tài khoản khách (không có vai trò nội bộ), gồm cả tài khoản đang chờ xoá.</summary>
    private IQueryable<User> Customers()
        => db.Users.IgnoreQueryFilters().AsNoTracking()
            .Where(u => u.RoleAssignment == null || u.RoleAssignment.RoleId == UserRole.User);

    /// <summary>Chiếu sau khi lọc: EF không dịch được điều kiện đặt trên thuộc tính của một record đã dựng bằng constructor.</summary>
    private static IQueryable<DataRequestCustomer> AsCustomers(IQueryable<User> users)
        => users.Select(u => new DataRequestCustomer(u.Id, u.Email, u.DeletedAt != null));

    private IQueryable<DataSubjectRequestRow> Project(IQueryable<DataSubjectRequest> requests)
        => from r in requests
           join a in db.Users.IgnoreQueryFilters() on r.AssigneeUserId equals (Guid?)a.Id into assignees
           from a in assignees.DefaultIfEmpty()
           join c in db.Users.IgnoreQueryFilters() on r.UserId equals (Guid?)c.Id into customers
           from c in customers.DefaultIfEmpty()
           select new DataSubjectRequestRow(r, a == null ? null : a.DisplayName, c == null ? null : c.Email, c != null && c.DeletedAt != null);
}
