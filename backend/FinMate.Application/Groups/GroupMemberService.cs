using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Groups;

/// <param name="Permissions">Chỉ có với chính mình hoặc khi người xem là chủ nhóm; người khác không cần biết quyền của nhau.</param>
public sealed record GroupMemberDto(
    Guid UserId,
    string DisplayName,
    bool IsActive,
    GroupRole Role,
    DateTimeOffset JoinedAt,
    IReadOnlyList<GroupPermission>? Permissions,
    IReadOnlyList<GroupPermission>? GrantedPermissions,
    IReadOnlyList<GroupPermission>? RevokedPermissions);

/// <param name="Role">Null = giữ nguyên. Đổi vai trò thì quyền ghi đè cũ bị xóa, trừ khi truyền kèm quyền mới.</param>
public sealed record UpdateGroupMemberCommand(
    Guid UserId,
    Guid GroupId,
    Guid TargetUserId,
    GroupRole? Role,
    IReadOnlyList<GroupPermission>? GrantedPermissions,
    IReadOnlyList<GroupPermission>? RevokedPermissions);

public interface IGroupMemberService
{
    Task<IReadOnlyList<GroupMemberDto>> ListAsync(Guid groupId, Guid userId, CancellationToken ct = default);
    Task<GroupMemberDto> UpdateAsync(UpdateGroupMemberCommand command, CancellationToken ct = default);
    Task RemoveAsync(Guid groupId, Guid userId, Guid targetUserId, CancellationToken ct = default);
    Task LeaveAsync(Guid groupId, Guid userId, CancellationToken ct = default);
    Task TransferOwnershipAsync(Guid groupId, Guid userId, Guid newOwnerUserId, CancellationToken ct = default);

    /// <summary>Tự bật hoặc tắt cảnh báo của nhóm này cho riêng mình; chủ nhóm không quyết thay được.</summary>
    Task SetAlertsAsync(Guid groupId, Guid userId, bool enabled, CancellationToken ct = default);
}

public class GroupMemberService : IGroupMemberService
{
    /// <summary>Tên hiển thị thay cho người đã yêu cầu xóa tài khoản: họ đã rút khỏi hệ thống, tên không nên còn hiện ra.</summary>
    internal const string InactiveMemberName = "Thành viên không còn hoạt động";

    /// <summary>Tên hiện trên dòng quỹ của người đã xoá cứng tài khoản (Phase 85, BR-FUND-14/15): dòng ở lại nhưng không còn biết là của ai.</summary>
    internal const string FormerMemberName = "Thành viên cũ";

    private readonly IGroupRepository _groups;
    private readonly IGroupFinanceRepository _finance;
    private readonly IGroupAccessService _access;
    private readonly IAuditLogService _audit;

    public GroupMemberService(IGroupRepository groups, IGroupFinanceRepository finance, IGroupAccessService access, IAuditLogService audit)
    {
        _groups = groups;
        _finance = finance;
        _access = access;
        _audit = audit;
    }

    public async Task<IReadOnlyList<GroupMemberDto>> ListAsync(Guid groupId, Guid userId, CancellationToken ct = default)
    {
        var access = await _access.RequireAsync(groupId, userId, GroupPermission.ViewOverview, ct);
        var members = await _groups.ListActiveMembersAsync(groupId, ct);
        return members.Select(m => ToDto(m, access, userId)).ToList();
    }

    public async Task<GroupMemberDto> UpdateAsync(UpdateGroupMemberCommand command, CancellationToken ct = default)
    {
        var access = await _access.RequireOwnerAsync(command.GroupId, command.UserId, ct);
        if (command.TargetUserId == command.UserId)
        {
            throw new BusinessRuleException(GroupErrorCodes.CannotChangeSelf, "Không thể tự đổi vai trò hoặc quyền của chính mình.");
        }

        if (command.Role == GroupRole.Owner)
        {
            throw new BusinessRuleException(GroupErrorCodes.InvalidOwnerAssignment, "Dùng chức năng chuyển chủ nhóm để đổi chủ.");
        }

        var role = await _groups.RunWithGroupLockedAsync(command.GroupId, async () =>
        {
            await RequireActorStillAsync(access, m => m.Role == GroupRole.Owner, ct);
            var target = await RequireActiveTargetAsync(command.GroupId, command.TargetUserId, ct);
            ApplyChanges(target, command);
            var now = DateTimeOffset.UtcNow;
            target.UpdatedAt = now;

            _groups.AddActivity(GroupService.NewActivity(command.GroupId, command.UserId, GroupActivityType.MemberUpdated, command.TargetUserId, now));
            await _groups.SaveChangesAsync(ct);
            return target.Role;
        }, ct);
        await _audit.LogAsync(AuditEvents.GroupMemberUpdated, command.UserId, metadata: new { command.GroupId, command.TargetUserId, Role = role.ToString() }, ct: ct);

        var view = (await _groups.ListActiveMembersAsync(command.GroupId, ct)).Single(m => m.Member.UserId == command.TargetUserId);
        return ToDto(view, access, command.UserId);
    }

    public async Task RemoveAsync(Guid groupId, Guid userId, Guid targetUserId, CancellationToken ct = default)
    {
        var access = await _access.RequireAsync(groupId, userId, GroupPermission.RemoveMembers, ct);
        if (targetUserId == userId)
        {
            throw new BusinessRuleException(GroupErrorCodes.CannotChangeSelf, "Dùng chức năng rời nhóm để tự rời khỏi nhóm.");
        }

        await _groups.RunWithGroupLockedAsync(groupId, async () =>
        {
            var actor = await RequireActorStillAsync(access, m => Permissions(access.Group, m).HasFlag(GroupPermission.RemoveMembers), ct);
            var target = await RequireActiveTargetAsync(groupId, targetUserId, ct);
            if (!GroupPermissions.Outranks(actor.Role, target.Role))
            {
                throw new ForbiddenException("Bạn chỉ xóa được thành viên có vai trò thấp hơn mình.");
            }

            var now = DateTimeOffset.UtcNow;
            target.LeftAt = now;
            target.UpdatedAt = now;
            await StopAutoSharingAsync(groupId, targetUserId, now, ct);
            _groups.AddActivity(GroupService.NewActivity(groupId, userId, GroupActivityType.MemberRemoved, targetUserId, now));
            await _groups.SaveChangesAsync(ct);
            return true;
        }, ct);
        await _audit.LogAsync(AuditEvents.GroupMemberRemoved, userId, metadata: new { GroupId = groupId, TargetUserId = targetUserId }, ct: ct);
    }

    public async Task LeaveAsync(Guid groupId, Guid userId, CancellationToken ct = default)
    {
        await _access.RequireMemberAsync(groupId, userId, ct);
        await _groups.RunWithGroupLockedAsync(groupId, async () =>
        {
            // Đọc lại sau khi khoá: một lượt chuyển chủ vừa commit có thể đã biến người này thành chủ (G1).
            var self = await _groups.GetActiveMemberFreshAsync(groupId, userId, ct) ?? throw new NotFoundException("Group", groupId);
            if (self.Role == GroupRole.Owner)
            {
                throw new BusinessRuleException(GroupErrorCodes.OwnerMustTransfer, "Chủ nhóm cần chuyển quyền chủ nhóm cho người khác, hoặc xóa nhóm, trước khi rời.");
            }

            var now = DateTimeOffset.UtcNow;
            self.LeftAt = now;
            self.UpdatedAt = now;
            await StopAutoSharingAsync(groupId, userId, now, ct);
            _groups.AddActivity(GroupService.NewActivity(groupId, userId, GroupActivityType.MemberLeft, userId, now));
            await _groups.SaveChangesAsync(ct);
            return true;
        }, ct);
        await _audit.LogAsync(AuditEvents.GroupMemberLeft, userId, metadata: new { GroupId = groupId }, ct: ct);
    }

    public async Task TransferOwnershipAsync(Guid groupId, Guid userId, Guid newOwnerUserId, CancellationToken ct = default)
    {
        var access = await _access.RequireOwnerAsync(groupId, userId, ct);
        if (newOwnerUserId == userId)
        {
            throw new BusinessRuleException(GroupErrorCodes.InvalidOwnerAssignment, "Bạn đang là chủ nhóm.");
        }

        await _groups.RunWithGroupLockedAsync(groupId, async () =>
        {
            var owner = await RequireActorStillAsync(access, m => m.Role == GroupRole.Owner, ct);
            var newOwner = await RequireActiveTargetAsync(groupId, newOwnerUserId, ct);
            _groups.AddActivity(GroupService.NewActivity(groupId, userId, GroupActivityType.OwnershipTransferred, newOwnerUserId, DateTimeOffset.UtcNow));
            await _groups.TransferOwnershipAsync(owner, newOwner, ct);
            return true;
        }, ct);
        await _audit.LogAsync(AuditEvents.GroupOwnershipTransferred, userId, metadata: new { GroupId = groupId, NewOwnerUserId = newOwnerUserId }, ct: ct);
    }

    public async Task SetAlertsAsync(Guid groupId, Guid userId, bool enabled, CancellationToken ct = default)
    {
        var access = await _access.RequireMemberAsync(groupId, userId, ct);
        access.Member.AlertsEnabled = enabled;
        access.Member.UpdatedAt = DateTimeOffset.UtcNow;
        await _groups.SaveChangesAsync(ct);
    }

    /// <summary>Vào lại nhóm không được âm thầm chia sẻ tiếp: họ phải tự đặt lại quy tắc.</summary>
    private async Task StopAutoSharingAsync(Guid groupId, Guid userId, DateTimeOffset now, CancellationToken ct)
    {
        foreach (var rule in await _finance.ListRulesAsync(groupId, userId, ct))
        {
            rule.IsActive = false;
            rule.UpdatedAt = now;
        }
    }

    private static void ApplyChanges(GroupMember target, UpdateGroupMemberCommand command)
    {
        if (command.Role is { } role && role != target.Role)
        {
            target.Role = role;
            target.PermissionsGranted = GroupPermission.None;
            target.PermissionsRevoked = GroupPermission.None;
        }

        if (command.GrantedPermissions is not null)
        {
            target.PermissionsGranted = GroupPermissions.Combine(command.GrantedPermissions);
        }

        if (command.RevokedPermissions is not null)
        {
            target.PermissionsRevoked = GroupPermissions.Combine(command.RevokedPermissions);
        }
    }

    /// <summary>Đọc lại người đích sau khi khoá nhóm (Phase 106, M3): họ có thể vừa rời, bị xoá hoặc đổi vai trò.</summary>
    private async Task<GroupMember> RequireActiveTargetAsync(Guid groupId, Guid targetUserId, CancellationToken ct)
        => await _groups.GetActiveMemberFreshAsync(groupId, targetUserId, ct) ?? throw new NotFoundException("GroupMember", targetUserId);

    /// <summary>
    /// Phase 106 (G1, M3): quyền của người thao tác đã kiểm trước khi khoá; đọc lại sau khi khoá, và nếu nó vừa đổi (bị chuyển mất quyền chủ,
    /// bị thu quyền, đã rời) thì báo 409 <c>CONCURRENT_UPDATE</c>: yêu cầu hợp lệ lúc gửi, chỉ thua một thao tác đồng thời.
    /// </summary>
    private async Task<GroupMember> RequireActorStillAsync(GroupAccess access, Func<GroupMember, bool> allowed, CancellationToken ct)
    {
        var actor = await _groups.GetActiveMemberFreshAsync(access.Group.Id, access.Member.UserId, ct);
        return actor is not null && allowed(actor)
            ? actor
            : throw new ConflictException(ConcurrencyErrorCodes.ConcurrentUpdate, "Nhóm vừa được thay đổi ở nơi khác. Vui lòng tải lại và thử lại.");
    }

    private static GroupPermission Permissions(Group group, GroupMember member)
        => GroupPermissions.Effective(member.Role, group.TransactionVisibility, member.PermissionsGranted, member.PermissionsRevoked);

    private static GroupMemberDto ToDto(GroupMemberView view, GroupAccess viewer, Guid viewerUserId)
    {
        var member = view.Member;
        var showPermissions = member.UserId == viewerUserId || viewer.Member.Role == GroupRole.Owner;
        return new GroupMemberDto(
            member.UserId,
            view.IsUserActive ? view.DisplayName : InactiveMemberName,
            view.IsUserActive,
            member.Role,
            member.JoinedAt,
            showPermissions ? GroupPermissions.Expand(GroupPermissions.Effective(member.Role, viewer.Group.TransactionVisibility, member.PermissionsGranted, member.PermissionsRevoked)) : null,
            showPermissions ? GroupPermissions.Expand(member.PermissionsGranted) : null,
            showPermissions ? GroupPermissions.Expand(member.PermissionsRevoked) : null);
    }
}
