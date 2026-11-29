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

    /// <summary>Issue 8: lỗi lưu là do chỉ mục "một dòng mở từ ticket mỗi khách".</summary>
    bool IsDuplicateOpenTicketRow(Exception exception);

    /// <summary>Bỏ khỏi DbContext một dòng chưa lưu được và các event chưa lưu của nó.</summary>
    void DiscardPending(Guid requestId);

    /// <summary>Dòng đang mở của khách theo loại (tối đa một cho <c>access</c>/<c>erasure</c>, chỉ mục duy nhất một phần). Có theo dõi thay đổi.</summary>
    Task<DataSubjectRequest?> FindOpenAsync(Guid userId, DataSubjectRequestType type, CancellationToken ct = default);

    /// <summary>Có theo dõi thay đổi.</summary>
    Task<DataSubjectRequest?> GetByDeletionRequestAsync(Guid deletionRequestId, CancellationToken ct = default);

    /// <summary>Có theo dõi thay đổi.</summary>
    Task<DataSubjectRequest?> GetAsync(Guid id, CancellationToken ct = default);

    /// <summary>Security review PR #43: dòng đang mở mà khách tạo qua ticket (tối đa một mỗi khách). Có theo dõi thay đổi.</summary>
    Task<DataSubjectRequest?> FindOpenFromTicketAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Dòng đã có event <c>linked</c> cho ticket này (ticket được gom vào dòng).</summary>
    Task<bool> HasLinkedTicketAsync(Guid requestId, Guid ticketId, CancellationToken ct = default);

    /// <summary>Các dòng đang mở có <c>TicketId</c> là ticket này (mọi nguồn). Không theo dõi thay đổi.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListOpenForTicketAsync(Guid ticketId, CancellationToken ct = default);

    /// <summary>S10: dòng đang mở gắn với ticket, mốc tiếp nhận được theo dõi và chưa đạt. Có theo dõi thay đổi.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListAwaitingAcknowledgementForTicketAsync(Guid ticketId, CancellationToken ct = default);

    // Cảnh báo hạn (D14).

    /// <summary>Dòng đang mở có ít nhất một mốc tới hạn trước <paramref name="dueSoonUntil"/> mà chưa báo đủ. Không theo dõi thay đổi.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListNeedingAlertsAsync(DateTimeOffset dueSoonUntil, CancellationToken ct = default);

    /// <summary>
    /// Giữ dòng cho một lượt gửi email hạn tới <paramref name="until"/> (một UPDATE có điều kiện: dòng còn mở và chưa có khoá còn hạn lúc <paramref name="now"/>).
    /// False nếu lượt khác đang giữ. Khoá tự hết hạn nên lượt chạy chết giữa chừng không làm mất email.
    /// </summary>
    Task<bool> TryLeaseAlertsAsync(Guid requestId, DateTimeOffset now, DateTimeOffset until, CancellationToken ct = default);

    /// <summary>Đọc lại dòng sau khi giữ khoá (không theo dõi thay đổi), để không gửi theo bản đọc cũ.</summary>
    Task<DataSubjectRequest?> GetUntrackedAsync(Guid requestId, CancellationToken ct = default);

    /// <summary>Ghi đã báo một ô, CHỈ sau khi email đã gửi được. Báo quá hạn điền luôn ô sắp hạn nếu còn trống.</summary>
    Task MarkAlertSentAsync(Guid requestId, DataRequestAlertSlot slot, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Bỏ khoá khi lượt chạy xong (thành công hay lỗi).</summary>
    Task ReleaseAlertLeaseAsync(Guid requestId, CancellationToken ct = default);

    /// <summary>Tài khoản nội bộ đang hoạt động (không khoá, không chờ xoá) có một trong các vai trò.</summary>
    Task<IReadOnlyList<DataRequestStaffRecipient>> ListStaffRecipientsAsync(IReadOnlyCollection<UserRole> roles, CancellationToken ct = default);

    /// <summary>D17: yêu cầu của chính khách, mới nhất trước.</summary>
    Task<IReadOnlyList<DataSubjectRequest>> ListForCustomerAsync(Guid userId, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);

    // Hàng chờ của đội vận hành (D13).

    Task<IReadOnlyList<DataSubjectRequestRow>> ListAsync(DataSubjectRequestListFilter filter, CancellationToken ct = default);
    Task<DataSubjectRequestRow?> GetRowAsync(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<DataSubjectRequestEvent>> GetEventsAsync(Guid requestId, CancellationToken ct = default);

    /// <summary>
    /// S7, security review PR #43: giới hạn tra khách mỗi nhân viên, đếm NGUYÊN TỬ trong DB. Trong một transaction giữ advisory lock theo nhân viên, đếm audit
    /// <paramref name="auditEvent"/> của nhân viên đó từ <paramref name="since"/>; còn dưới <paramref name="limit"/> thì chạy <paramref name="writeAudit"/>
    /// (ghi audit của lượt tra, cùng DbContext nên cùng transaction) rồi commit; đủ rồi thì không ghi gì và trả lượt cũ nhất đang được đếm (để tính lúc thử lại).
    /// Hai lượt cùng lúc xếp hàng sau khoá nên không lượt nào vượt giới hạn.
    /// </summary>
    Task<CountedAuditResult> TryCountedAuditAsync(Guid actorId, string auditEvent, DateTimeOffset since, int limit, Func<Task> writeAudit, CancellationToken ct = default);

    /// <summary>
    /// Security review PR #43 (Issue 4): lưu các thay đổi đang chờ (dòng nhân viên vừa tạo) chỉ khi nhân viên đó tạo chưa tới <paramref name="limit"/> dòng
    /// từ <paramref name="since"/>. Đếm và lưu trong một transaction giữ advisory lock theo nhân viên, nên gửi song song cũng không vượt.
    /// </summary>
    Task<CountedAuditResult> TrySaveStaffCreatedAsync(Guid actorId, DateTimeOffset since, int limit, CancellationToken ct = default);

    /// <summary>S7: khớp email chính xác (không phân biệt hoa thường), gồm tài khoản đang chờ xoá; chỉ tài khoản khách (vai trò <c>User</c>).</summary>
    Task<DataRequestCustomer?> FindCustomerByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>Gồm tài khoản đang chờ xoá; null nếu không tồn tại hoặc không phải tài khoản khách.</summary>
    Task<DataRequestCustomer?> FindCustomerAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Review PR #43 (6): trạng thái việc của khách mà dòng đang gắn (yêu cầu xoá / gói xuất).</summary>
    Task<DataRequestLinkState> GetLinkStateAsync(DataSubjectRequest request, CancellationToken ct = default);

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

public enum DataRequestLinkState
{
    /// <summary>Không gắn gì, hoặc việc gắn kèm đã xong (dòng khi đó thường đã tự đóng).</summary>
    None,

    /// <summary>Yêu cầu xoá còn <c>pending</c>, hoặc gói xuất đang <c>Pending</c> / <c>Running</c>: dòng sẽ tự đóng, không đóng tay.</summary>
    InProgress,

    /// <summary>Gói xuất đã ở trạng thái cuối mà không thành (<c>Failed</c>, hoặc <c>Expired</c> chưa từng <c>Ready</c>).</summary>
    ExportFailed,
}

public enum DataRequestAlertSlot
{
    AckDueSoon,
    AckOverdue,
    CompleteDueSoon,
    CompleteOverdue,
}

public sealed record DataRequestStaffRecipient(Guid UserId, string Email, UserRole Role);

public sealed record CountedAuditResult(bool Allowed, DateTimeOffset? OldestCounted);

public sealed record DataRequestCustomer(Guid UserId, string Email, bool DeletionPending);
