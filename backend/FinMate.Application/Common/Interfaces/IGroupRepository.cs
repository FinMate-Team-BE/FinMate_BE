using FinMate.Domain.Entities;

namespace FinMate.Application.Common.Interfaces;

/// <param name="IsUserActive">False khi tài khoản đã yêu cầu xóa; tên không được hiển thị nữa.</param>
public sealed record GroupMemberView(GroupMember Member, string DisplayName, bool IsUserActive);

/// <param name="SharedGroupCount">Số nhóm người gọi và người này cùng tham gia (ngoài nhóm đang mời).</param>
public sealed record GroupInviteCandidate(Guid UserId, string DisplayName, string FinMateId, int SharedGroupCount);

public sealed record GroupWithMembership(Group Group, GroupMember Member, int MemberCount);

public sealed record GroupActivityPage(IReadOnlyList<GroupActivity> Items, string? NextCursor);

/// <summary>Truy cập nhóm cố ý nằm tách khỏi các repository theo <c>userId</c>: quyền được kiểm ở <c>IGroupAccessService</c> trước khi gọi vào đây.</summary>
public interface IGroupRepository
{
    Task<Group?> GetByIdAsync(Guid groupId, CancellationToken ct = default);

    /// <summary>Nhóm (chưa xóa) có mã tham gia chung đúng như <paramref name="code"/>, kể cả đang tắt: caller kiểm cờ.</summary>
    Task<Group?> GetByJoinCodeAsync(string code, CancellationToken ct = default);
    Task<GroupMember?> GetActiveMemberAsync(Guid groupId, Guid userId, CancellationToken ct = default);

    /// <summary>Gồm cả người đã rời, để vào lại dùng lại đúng dòng cũ.</summary>
    Task<GroupMember?> GetMemberAsync(Guid groupId, Guid userId, CancellationToken ct = default);

    Task<List<GroupWithMembership>> ListForUserAsync(Guid userId, CancellationToken ct = default);
    Task<List<GroupMemberView>> ListActiveMembersAsync(Guid groupId, CancellationToken ct = default);
    Task<List<Guid>> ListOwnedGroupIdsAsync(Guid userId, CancellationToken ct = default);
    Task<int> CountActiveMembersAsync(Guid groupId, CancellationToken ct = default);
    Task<int> CountGroupsForUserAsync(Guid userId, CancellationToken ct = default);

    void AddGroup(Group group);
    void AddMember(GroupMember member);
    void AddActivity(GroupActivity activity);
    void AddInvitation(GroupInvitation invitation);

    Task<GroupInvitation?> GetInvitationAsync(Guid groupId, Guid invitationId, CancellationToken ct = default);
    Task<GroupInvitation?> GetInvitationByTokenHashAsync(string tokenHash, CancellationToken ct = default);
    Task<List<GroupInvitation>> ListPendingInvitationsAsync(Guid groupId, DateTimeOffset now, CancellationToken ct = default);
    Task<int> CountPendingInvitationsAsync(Guid groupId, DateTimeOffset now, CancellationToken ct = default);
    /// <summary>Người cùng nhóm với <paramref name="userId"/> ở nhóm khác, chưa ở trong nhóm này và chưa có lời mời chờ; nhiều nhóm chung trước.</summary>
    Task<List<GroupInviteCandidate>> ListInviteCandidatesAsync(Guid userId, Guid groupId, DateTimeOffset now, int limit, CancellationToken ct = default);

    Task<GroupActivityPage> ListActivitiesAsync(Guid groupId, string? cursor, int limit, CancellationToken ct = default);

    /// <summary>
    /// Hạ chủ cũ và nâng chủ mới trong một DB transaction, theo đúng thứ tự: chỉ mục "một chủ" không cho phép có hai chủ dù chỉ một câu lệnh.
    /// Đang lồng trong transaction khác (khoá nhóm) thì dùng transaction đó. Vướng chỉ mục "một chủ" thì ném 409 <c>CONCURRENT_UPDATE</c>.
    /// </summary>
    Task TransferOwnershipAsync(GroupMember currentOwner, GroupMember newOwner, CancellationToken ct = default);

    /// <summary>
    /// Phase 106 (G1, M3): đọc lại thành viên đang hoạt động từ DB, kể cả khi bản ghi đã được theo dõi từ trước (EF không tự ghi đè giá trị
    /// của bản đang theo dõi). Gọi bên trong <see cref="RunWithGroupLockedAsync{T}"/>, sau khi đã khoá, để kiểm trên trạng thái mới nhất.
    /// </summary>
    Task<GroupMember?> GetActiveMemberFreshAsync(Guid groupId, Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Phase 105 (#2, #4): chạy <paramref name="work"/> trong một DB transaction giữ khoá hàng <c>groups</c> (<c>FOR NO KEY UPDATE</c>), để các
    /// bước "kiểm rồi ghi" theo nhóm (tất toán, nhắc nợ; Phase 106: chuyển chủ, rời, xoá thành viên, đổi vai trò) chạy lần lượt. Thứ tự khoá: chỉ hàng <c>groups</c> này, không khoá thêm hàng nào khác
    /// bằng tay; các INSERT bên trong chỉ lấy khoá ngầm <c>FOR KEY SHARE</c> của khoá ngoại (groups, users), không xung đột với <c>NO KEY UPDATE</c>,
    /// nên tạo hóa đơn hay thêm hoạt động của nhóm ở nơi khác không phải chờ. Không gửi push hay gọi ra ngoài bên trong <paramref name="work"/>.
    /// Đang lồng trong một transaction khác thì dùng transaction đó và để nó commit.
    /// </summary>
    Task<T> RunWithGroupLockedAsync<T>(Guid groupId, Func<Task<T>> work, CancellationToken ct = default);

    /// <summary>Lưu mọi thay đổi đang theo dõi. Hai thao tác đồng thời đụng ràng buộc thành viên thì ném 409, không phải 500.</summary>
    Task SaveChangesAsync(CancellationToken ct = default);
}
