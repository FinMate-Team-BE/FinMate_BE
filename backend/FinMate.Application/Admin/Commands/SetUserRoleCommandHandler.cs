using FinMate.Application.Ops;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Domain.Enums;
using FluentValidation;

namespace FinMate.Application.Admin.Commands;

public class SetUserRoleCommandHandler : ISetUserRoleCommandHandler
{
    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IAuditLogService _auditLogService;
    private readonly IValidator<SetUserRoleCommand> _validator;
    private readonly IOpsAccessService _access;
    private readonly IAccessTokenRevocationStore? _revocation;
    private readonly IOpsNotificationService? _notifications;

    public SetUserRoleCommandHandler(
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IAuditLogService auditLogService,
        IValidator<SetUserRoleCommand> validator,
        IOpsAccessService access,
        IAccessTokenRevocationStore? revocation = null,
        IOpsNotificationService? notifications = null)
    {
        _notifications = notifications;
        _access = access;
        _revocation = revocation;
        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _auditLogService = auditLogService;
        _validator = validator;
    }

    public async Task<AdminUserDto> HandleAsync(
        SetUserRoleCommand command, CancellationToken ct = default)
    {
        await _validator.ValidateAndThrowAsync(command, ct);

        // Review PR #48 (TP4): vai trò trong token sống tới 15 phút sau khi người cấp bị hạ quyền hoặc khoá. Cấp vai trò là việc nhạy cảm
        // nhất của trang quản trị, nên đọc lại người cấp từ DB: phải còn là Admin hoạt động.
        await _access.RequireAsync(command.AdminId, OpsCapability.ManageSystem, ct);

        // Chặn TRƯỚC khi nạp user: kể cả thăng chính mình cũng chặn, vì một admin tự nâng
        // quyền cho mình thì audit log mất hẳn ý nghĩa "ai trao quyền cho ai".
        if (command.AdminId == command.TargetUserId)
        {
            throw new BusinessRuleException(
                AdminErrorCodes.CannotChangeOwnRole,
                "Không thể tự đổi vai trò của chính mình. Nhờ một admin khác thực hiện.");
        }

        var user = await _userRepository.GetByIdAsync(command.TargetUserId, ct)
            ?? throw new NotFoundException("User", command.TargetUserId);

        if (user.Role == command.Role)
        {
            // PATCH nhận TRẠNG THÁI mong muốn nên gọi lại vẫn hợp lệ. Không ghi audit cho lần
            // gọi không đổi gì — cùng lý do với SetUserLockCommandHandler.
            return AdminMapper.ToDto(user);
        }

        if (command.Role.IsInternal() && user.DeletedAt is not null)
        {
            throw new BusinessRuleException(
                AdminErrorCodes.CannotPromoteDeletedUser,
                "Tài khoản này đang chờ xoá. Huỷ yêu cầu xoá trước khi cấp quyền quản trị.");
        }

        // Các kiểm tra phía trên chỉ để thất bại nhanh. Review PR #50: mọi thứ quyết định việc đổi vai trò phải đọc lại SAU khi có khoá, vì
        // trong lúc chờ khoá một request khác có thể đã thăng người đích lên Admin, hạ quyền người cấp, hay người đích đã xin xoá tài khoản.
        var previousRole = user.Role;
        var unchanged = false;

        // Review PR #48 (G10): đếm và lưu nằm sau cùng một khoá, nên hai Admin hạ quyền nhau cùng lúc không thể cùng đếm được 2 rồi cùng lưu.
        await _userRepository.RunWithAdminRoleLockAsync(async () =>
        {
            // Bỏ các thực thể đã nạp: EF trả lại đúng đối tượng đang theo dõi mà không nạp lại giá trị, nên không làm vậy thì "đọc lại" vẫn là dữ liệu cũ.
            _userRepository.DiscardLoadedEntities();
            await _access.RequireAsync(command.AdminId, OpsCapability.ManageSystem, ct);

            user = await _userRepository.GetByIdAsync(command.TargetUserId, ct)
                ?? throw new NotFoundException("User", command.TargetUserId);
            previousRole = user.Role;
            if (previousRole == command.Role)
            {
                unchanged = true;
                return;
            }

            if (command.Role.IsInternal() && user.DeletedAt is not null)
            {
                throw new BusinessRuleException(
                    AdminErrorCodes.CannotPromoteDeletedUser,
                    "Tài khoản này đang chờ xoá. Huỷ yêu cầu xoá trước khi cấp quyền quản trị.");
            }

            if (previousRole == UserRole.Admin && await _userRepository.CountActiveAdminsAsync(ct) <= 1)
            {
                // Đếm admin còn HOẠT ĐỘNG (chưa bị khoá). Hạ nốt người cuối là hệ thống không còn
                // ai quản trị được, mà đường cứu duy nhất là sửa ADMIN_SEED_* rồi khởi động lại
                // service — không làm được qua API.
                throw new BusinessRuleException(
                    AdminErrorCodes.CannotDemoteLastAdmin,
                    "Đây là admin hoạt động cuối cùng. Cấp quyền cho người khác trước khi hạ quyền tài khoản này.");
            }

            user.AssignRole(command.Role, command.AdminId);   // ghi lại ai cấp (user_roles.assigned_by_user_id)
            user.UpdatedAt = DateTimeOffset.UtcNow;
            await _userRepository.UpdateAsync(user, ct);
        }, ct);

        if (unchanged)
        {
            return AdminMapper.ToDto(user);
        }

        if (command.Role.Rank() < previousRole.Rank())
        {
            // Mọi lần giảm quyền, kể cả Admin xuống OpsManager. Vai trò nằm TRONG access token và không được tra lại DB mỗi request, nên phải làm cả hai:
            // thu hồi refresh token (chặn gia hạn) và đánh dấu thu hồi access token (IAccessTokenRevocationStore, mốc tính theo mili giây), để token cũ
            // còn ghi vai trò cũ bị 401 ngay; phiên đăng nhập lại sau đó mang vai trò mới và dùng được ngay.
            // Chỉ khi Redis lỗi thì phép kiểm tra cho qua (fail-open) và token cũ còn sống tới hết JWT_ACCESS_TTL_MINUTES (15 phút); refresh vẫn bị chặn.
            await _refreshTokenRepository.RevokeAllForUserAsync(user.Id, ct);
            if (_revocation is not null)
            {
                await _revocation.RevokeAllAsync(user.Id, ct);
            }
        }

        // Thăng quyền không cần thu hồi: RefreshTokenCommandHandler nạp lại user từ DB mỗi lần
        // refresh, nên vai trò mới tự có ở lần refresh kế tiếp mà không phải đá họ ra.

        await _auditLogService.LogAsync(
            AuditEvents.AdminUserRoleChanged,
            command.AdminId,
            command.IpAddress,
            new
            {
                targetUserId = user.Id,
                from = previousRole.ToString(),
                to = user.Role.ToString(),
                reason = command.Reason?.Trim(),
            },
            ct);

        // Audit trước, chuông sau (review PR #61, P2-1).
        // Đổi vai trò mà một đầu là nhân sự (thăng, hạ, thêm Admin mới): báo các Admin khác.
        if (_notifications is not null && (previousRole != UserRole.User || command.Role != UserRole.User))
        {
            await _notifications.NotifyCapabilityAsync(
                OpsNotificationType.StaffAccessChanged, OpsCapability.ManageSystem,
                "Có thay đổi quyền hạn nhân sự",
                "Vai trò hoặc trạng thái của một tài khoản nhân sự vừa thay đổi. Xem nhật ký quản trị để biết chi tiết.",
                "User", user.Id, new[] { command.AdminId, user.Id }, ct);
        }

        return AdminMapper.ToDto(user);
    }
}
