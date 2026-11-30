using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Common.Interfaces;

/// <param name="IncludeDeleted">
/// Bao gồm cả tài khoản đã soft delete. Mặc định false vì <c>User</c> có global query filter
/// <c>deleted_at IS NULL</c>; admin cần bật để đối chiếu yêu cầu xoá dữ liệu đang chờ 30 ngày.
/// </param>
public record UserListFilter(
    string? Search,
    UserRole? Role,
    bool? IsLocked,
    bool IncludeDeleted,
    string? Cursor,
    int Limit,
    bool InternalOnly = false);   // chỉ tài khoản có vai trò nội bộ (khác User): đội ngũ ở trang Phân quyền

public record UserListResult(IReadOnlyList<User> Items, string? NextCursor);

public interface IUserRepository
{
    Task<User?> GetByIdAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Nạp cả tài khoản đã soft delete. <c>User</c> có global filter <c>deleted_at IS NULL</c>
    /// nên <see cref="GetByIdAsync"/> giấu đúng dòng cần sửa khi huỷ một yêu cầu xoá.
    /// </summary>
    Task<User?> GetByIdIncludingDeletedAsync(Guid id, CancellationToken ct = default);

    /// <summary>
    /// Số admin còn thực sự quản trị được. Admin bị khoá KHÔNG tính: họ không đăng nhập nổi
    /// nên không phải đường cứu nếu admin cuối cùng bị hạ quyền.
    /// </summary>
    Task<int> CountActiveAdminsAsync(CancellationToken ct = default);

    /// <summary>
    /// Review PR #48 (G10): chạy <paramref name="work"/> trong một transaction giữ một advisory lock cố định cho mọi lần đổi vai trò, để
    /// "đếm Admin còn hoạt động" và "lưu vai trò mới" của hai Admin cùng lúc không đan xen nhau. Ném lỗi thì rollback.
    /// </summary>
    Task RunWithAdminRoleLockAsync(Func<Task> work, CancellationToken ct = default);

    /// <summary>
    /// Review PR #50: bỏ mọi thực thể DbContext của request đang theo dõi, để lần đọc sau lấy giá trị mới từ DB (EF trả lại đúng đối tượng
    /// đang theo dõi mà không nạp lại). Chỉ gọi khi không còn thay đổi nào chưa lưu.
    /// </summary>
    void DiscardLoadedEntities();

    /// <summary>
    /// Review PR #50: chạy <paramref name="work"/> trong một DB transaction trên cùng DbContext của request, nên mọi lần lưu bên trong (user,
    /// thu hồi refresh token, audit) cùng commit hoặc cùng rollback. Ném lỗi (kể cả huỷ request) thì rollback và ném lại.
    /// </summary>
    Task RunInTransactionAsync(Func<Task> work, CancellationToken ct = default);
    Task<User?> GetByEmailAsync(string email, CancellationToken ct = default);

    /// <summary>Tra theo mã đã chuẩn hoá (<c>FinMateIds.TryNormalize</c>). Tài khoản đã xóa mềm không trả về.</summary>
    Task<User?> GetByFinMateIdAsync(string finMateId, CancellationToken ct = default);
    Task<User?> GetByGoogleIdAsync(string googleId, CancellationToken ct = default);
    Task<bool> ExistsByEmailAsync(string email, CancellationToken ct = default);
    Task AddAsync(User user, CancellationToken ct = default);
    Task UpdateAsync(User user, CancellationToken ct = default);

    /// <summary>Danh sách cho màn hình quản trị — KHÔNG kèm dữ liệu tài chính (ARCHITECTURE.md §7.3).</summary>
    Task<UserListResult> GetPageAsync(UserListFilter filter, CancellationToken ct = default);
}
