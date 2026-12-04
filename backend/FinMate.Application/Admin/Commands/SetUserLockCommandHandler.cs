using FinMate.Application.Common;
using FinMate.Domain.Enums;
using FinMate.Application.Ops;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FluentValidation;

namespace FinMate.Application.Admin.Commands;

public class SetUserLockCommandHandler : ISetUserLockCommandHandler
{
    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IAuditLogService _auditLogService;
    private readonly IValidator<SetUserLockCommand> _validator;
    private readonly ISupportRepository? _support;
    private readonly IAccessTokenRevocationStore? _revocation;
    private readonly IOpsNotificationService? _notifications;

    public SetUserLockCommandHandler(
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IAuditLogService auditLogService,
        IValidator<SetUserLockCommand> validator,
        ISupportRepository? support = null,
        IAccessTokenRevocationStore? revocation = null,
        IOpsNotificationService? notifications = null)
    {
        _notifications = notifications;
        _support = support;
        _revocation = revocation;
        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _auditLogService = auditLogService;
        _validator = validator;
    }

    public async Task<AdminUserDto> HandleAsync(
        SetUserLockCommand command, CancellationToken ct = default)
    {
        await _validator.ValidateAndThrowAsync(command, ct);

        if (command.IsLocked && command.AdminId == command.TargetUserId)
        {
            throw new BusinessRuleException(
                AdminErrorCodes.CannotLockSelf,
                "Không thể tự khóa tài khoản của chính mình.");
        }

        var user = await _userRepository.GetByIdAsync(command.TargetUserId, ct)
            ?? throw new NotFoundException("User", command.TargetUserId);

        if (user.IsLocked == command.IsLocked)
        {
            // PATCH nhận TRẠNG THÁI mong muốn nên gọi lại vẫn hợp lệ. Không ghi audit cho lần
            // gọi không đổi gì — nhật ký đầy những dòng "khóa một tài khoản đã khóa" thì mất
            // tác dụng của chính nó.
            return AdminMapper.ToDto(user);
        }

        user.IsLocked = command.IsLocked;
        user.UpdatedAt = DateTimeOffset.UtcNow;
        await _userRepository.UpdateAsync(user, ct);

        if (command.IsLocked)
        {
            // Vai trò và danh tính nằm trong access token, không tra lại DB mỗi request. Thu hồi
            // refresh token chặn họ gia hạn; đánh dấu thu hồi access token chặn luôn phiên đang cầm,
            // nên khóa có hiệu lực ngay chứ không đợi hết TTL (15 phút). Chỉ khi Redis lỗi (fail-open) thì token cũ còn sống tới hết TTL;
            // refresh vẫn bị chặn và RefreshTokenCommandHandler từ chối tài khoản bị khoá.
            await _refreshTokenRepository.RevokeAllForUserAsync(user.Id, ct);
            if (_revocation is not null)
            {
                await _revocation.RevokeAllAsync(user.Id, ct);
            }

            // Có thể chính kẻ chiếm tài khoản đã bấm đồng ý, nên mở khóa sau đó không được làm quyền cũ sống lại.
            if (_support is not null)
            {
                await _support.EndGrantsForRequesterAsync(user.Id, user.UpdatedAt, ct);
            }
        }

        await _auditLogService.LogAsync(
            command.IsLocked ? AuditEvents.AdminUserLocked : AuditEvents.AdminUserUnlocked,
            command.AdminId,
            command.IpAddress,
            new { targetUserId = user.Id, reason = command.Reason?.Trim() },
            ct);

        // Audit trước, chuông sau: chuông không bao giờ được làm mất dòng audit của việc đã lưu (review PR #61, P2-1).
        // Khóa khách là việc thường ngày; khóa hay mở khóa nhân sự mới là thay đổi quyền hạn.
        if (_notifications is not null && user.Role != UserRole.User)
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
