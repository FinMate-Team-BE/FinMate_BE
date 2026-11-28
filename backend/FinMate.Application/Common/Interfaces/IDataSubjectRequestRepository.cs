using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Common.Interfaces;

/// <summary>
/// Sổ yêu cầu dữ liệu cá nhân (Phase 98). <see cref="Add"/>/<see cref="AddEvent"/> chỉ thêm vào DbContext dùng chung của request:
/// người gọi lưu một lần cùng thay đổi của chính nó (S3), không có lần lưu riêng cho sổ.
/// </summary>
public interface IDataSubjectRequestRepository
{
    void Add(DataSubjectRequest request);
    void AddEvent(DataSubjectRequestEvent evt);

    /// <summary>Dòng đang mở của khách theo loại (tối đa một cho <c>access</c>/<c>erasure</c>, chỉ mục duy nhất một phần). Có theo dõi thay đổi.</summary>
    Task<DataSubjectRequest?> FindOpenAsync(Guid userId, DataSubjectRequestType type, CancellationToken ct = default);

    /// <summary>Có theo dõi thay đổi.</summary>
    Task<DataSubjectRequest?> GetByDeletionRequestAsync(Guid deletionRequestId, CancellationToken ct = default);

    /// <summary>Có theo dõi thay đổi.</summary>
    Task<DataSubjectRequest?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>S10: dòng đang mở gắn với ticket, mốc tiếp nhận được theo dõi và chưa đạt. Có theo dõi thay đổi.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListAwaitingAcknowledgementForTicketAsync(Guid ticketId, CancellationToken ct = default);

    // Cảnh báo hạn (D14).

    /// <summary>Dòng đang mở có ít nhất một mốc tới hạn trước <paramref name="dueSoonUntil"/> mà chưa báo đủ. Không theo dõi thay đổi.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListNeedingAlertsAsync(DateTimeOffset dueSoonUntil, CancellationToken ct = default);

    /// <summary>Đánh dấu đã báo một ô (một UPDATE có điều kiện cột còn null). False nếu đã có người báo hoặc dòng không còn mở. Báo quá hạn điền luôn ô sắp hạn.</summary>
    Task<bool> TryClaimAlertAsync(Guid requestId, DataRequestAlertSlot slot, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Gửi email lỗi: trả ô về null để lần chạy sau thử lại.</summary>
    Task ReleaseAlertAsync(Guid requestId, DataRequestAlertSlot slot, CancellationToken ct = default);

    /// <summary>Tài khoản nội bộ đang hoạt động (không khoá, không chờ xoá) có một trong các vai trò.</summary>
    Task<IReadOnlyList<DataRequestStaffRecipient>> ListStaffRecipientsAsync(IReadOnlyCollection<UserRole> roles, CancellationToken ct = default);

    /// <summary>D17: yêu cầu của chính khách, mới nhất trước.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListForCustomerAsync(Guid userId, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);

    // Hàng chờ của đội vận hành (D13).

    Task<IReadOnlyList<DataSubjectRequestRow>> ListAsync(DataSubjectRequestListFilter filter, CancellationToken ct = default);
    Task<DataSubjectRequestRow?> GetRowAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<DataSubjectRequestEvent>> GetEventsAsync(Guid requestId, CancellationToken ct = default);

    /// <summary>S7: khớp email chính xác (không phân biệt hoa thường), gồm tài khoản đang chờ xoá; chỉ tài khoản khách (vai trò <c>User</c>).</summary>
    Task<DataRequestCustomer?> FindCustomerByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>Gồm tài khoản đang chờ xoá; null nếu không tồn tại hoặc không phải tài khoản khách.</summary>
    Task<DataRequestCustomer?> FindCustomerAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Lịch xoá cứng của yêu cầu xoá gắn với dòng (để hiện ở chi tiết).</summary>
    Task<DateTimeOffset?> GetScheduledHardDeleteAtAsync(Guid deletionRequestId, CancellationToken ct = default);
}

/// <param name="Status"><c>open</c> (mặc định, S5), <c>closed</c> hoặc <c>all</c>.</param>
/// <param name="Assignee"><c>me</c>, <c>none</c> hoặc id nhân viên; null là mọi người.</param>
/// <param name="Due"><c>overdue</c>, <c>dueSoon</c> hoặc null.</param>
public sealed record DataSubjectRequestListFilter(
    string Status,
    DataSubjectRequestType? Type,
    string? Assignee,
    Guid ActorId,
    string? Due,
    DateTimeOffset Now,
    int DueSoonHours,
    DateTimeOffset? CursorDue,
    Guid? CursorId,
    int Limit);

/// <param name="CustomerEmail">Null khi khách đã bị xoá cứng hoặc chưa xác định.</param>
public sealed record DataSubjectRequestRow(
    DataSubjectRequest Request,
    string? AssigneeName,
    string? CustomerEmail,
    bool CustomerDeletionPending);

public enum DataRequestAlertSlot
{
    AckDueSoon,
    AckOverdue,
    CompleteDueSoon,
    CompleteOverdue,
}

public sealed record DataRequestStaffRecipient(Guid UserId, string Email, UserRole Role);

public sealed record DataRequestCustomer(Guid UserId, string Email, bool DeletionPending);
