using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Infrastructure.Persistence.Repositories;

public sealed class DataSubjectRequestRepository(FinMateDbContext db) : IDataSubjectRequestRepository
{
    public void Add(DataSubjectRequest request) => db.DataSubjectRequests.Add(request);

    public void AddEvent(DataSubjectRequestEvent evt) => db.DataSubjectRequestEvents.Add(evt);

    public Task<DataSubjectRequest?> FindOpenAsync(Guid userId, DataSubjectRequestType type, CancellationToken ct = default)
        => db.DataSubjectRequests
            .Where(r => r.UserId == userId && r.Type == type && r.Status == DataSubjectRequestStatus.Open)
            .OrderBy(r => r.ReceivedAt)
            .FirstOrDefaultAsync(ct);

    public Task<DataSubjectRequest?> GetByDeletionRequestAsync(Guid deletionRequestId, CancellationToken ct = default)
        => db.DataSubjectRequests.FirstOrDefaultAsync(r => r.DeletionRequestId == deletionRequestId, ct);

    public Task<DataSubjectRequest?> GetAsync(Guid id, CancellationToken ct = default)
        => db.DataSubjectRequests.FirstOrDefaultAsync(r => r.Id == id, ct);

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

    public async Task<bool> TryClaimAlertAsync(Guid requestId, DataRequestAlertSlot slot, DateTimeOffset now, CancellationToken ct = default)
    {
        var open = db.DataSubjectRequests.Where(r => r.Id == requestId && r.Status == DataSubjectRequestStatus.Open);
        var updated = slot switch
        {
            DataRequestAlertSlot.AckDueSoon => await open.Where(r => r.AckDueSoonNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.AckDueSoonNotifiedAt, now), ct),
            DataRequestAlertSlot.AckOverdue => await open.Where(r => r.AckOverdueNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.AckOverdueNotifiedAt, now).SetProperty(r => r.AckDueSoonNotifiedAt, r => r.AckDueSoonNotifiedAt ?? now), ct),
            DataRequestAlertSlot.CompleteDueSoon => await open.Where(r => r.CompleteDueSoonNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.CompleteDueSoonNotifiedAt, now), ct),
            _ => await open.Where(r => r.CompleteOverdueNotifiedAt == null)
                .ExecuteUpdateAsync(s => s.SetProperty(r => r.CompleteOverdueNotifiedAt, now).SetProperty(r => r.CompleteDueSoonNotifiedAt, r => r.CompleteDueSoonNotifiedAt ?? now), ct),
        };
        return updated > 0;
    }

    public Task ReleaseAlertAsync(Guid requestId, DataRequestAlertSlot slot, CancellationToken ct = default)
    {
        var row = db.DataSubjectRequests.Where(r => r.Id == requestId);
        return slot switch
        {
            DataRequestAlertSlot.AckDueSoon => row.ExecuteUpdateAsync(s => s.SetProperty(r => r.AckDueSoonNotifiedAt, (DateTimeOffset?)null), ct),
            DataRequestAlertSlot.AckOverdue => row.ExecuteUpdateAsync(s => s.SetProperty(r => r.AckOverdueNotifiedAt, (DateTimeOffset?)null), ct),
            DataRequestAlertSlot.CompleteDueSoon => row.ExecuteUpdateAsync(s => s.SetProperty(r => r.CompleteDueSoonNotifiedAt, (DateTimeOffset?)null), ct),
            _ => row.ExecuteUpdateAsync(s => s.SetProperty(r => r.CompleteOverdueNotifiedAt, (DateTimeOffset?)null), ct),
        };
    }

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
            "closed" => query.Where(r => r.Status != DataSubjectRequestStatus.Open),
            "all" => query,
            _ => query.Where(r => r.Status == DataSubjectRequestStatus.Open),
        };
        if (filter.Type is { } type)
        {
            query = query.Where(r => r.Type == type);
        }

        query = filter.Assignee switch
        {
            null => query,
            "me" => query.Where(r => r.AssigneeUserId == filter.ActorId),
            "none" => query.Where(r => r.AssigneeUserId == null),
            var id when Guid.TryParse(id, out var assignee) => query.Where(r => r.AssigneeUserId == assignee),
            _ => query.Where(_ => false),
        };

        var soon = filter.Now.AddHours(filter.DueSoonHours);
        if (filter.Due == "overdue")
        {
            query = query.Where(r => r.Status == DataSubjectRequestStatus.Open
                && (r.CompleteDueAt < filter.Now || (r.AckDueAt != null && r.AcknowledgedAt == null && r.AckDueAt < filter.Now)));
        }
        else if (filter.Due == "dueSoon")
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

    public Task<DataRequestCustomer?> FindCustomerByEmailAsync(string email, CancellationToken ct = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return AsCustomers(Customers().Where(u => u.Email.ToLower() == normalized)).FirstOrDefaultAsync(ct);
    }

    public Task<DataRequestCustomer?> FindCustomerAsync(Guid userId, CancellationToken ct = default)
        => AsCustomers(Customers().Where(u => u.Id == userId)).FirstOrDefaultAsync(ct);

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
