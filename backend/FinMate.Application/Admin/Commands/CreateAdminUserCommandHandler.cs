using FinMate.Application.Auth;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentValidation;

namespace FinMate.Application.Admin.Commands;

/// <summary>
/// Admin tạo tài khoản cho nhân viên, quản lý hoặc người dùng. Mật khẩu KHÔNG do admin đặt và admin không nhìn thấy: hệ thống sinh mật khẩu tạm,
/// chỉ gửi vào email của người được mời, hết hạn sau <see cref="TemporaryPassword.Lifetime"/> và buộc đổi ở lần đăng nhập đầu.
/// </summary>
public class CreateAdminUserCommandHandler : ICreateAdminUserCommandHandler
{
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IAuditLogService _auditLogService;
    private readonly IValidator<CreateAdminUserCommand> _validator;
    private readonly IOpsAccessService _access;
    private readonly IEmailSender _emailSender;

    public CreateAdminUserCommandHandler(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        IAuditLogService auditLogService,
        IValidator<CreateAdminUserCommand> validator,
        IOpsAccessService access,
        IEmailSender emailSender)
    {
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _auditLogService = auditLogService;
        _validator = validator;
        _access = access;
        _emailSender = emailSender;
    }

    public async Task<CreateAdminUserResult> HandleAsync(CreateAdminUserCommand command, CancellationToken ct = default)
    {
        await _validator.ValidateAndThrowAsync(command, ct);

        // Cấp vai trò là việc nhạy cảm nhất của trang quản trị (xem SetUserRoleCommandHandler): đọc lại người làm từ DB, phải còn là Admin hoạt động.
        await _access.RequireAsync(command.AdminId, OpsCapability.ManageSystem, ct);

        var email = command.Email.Trim();
        if (await _userRepository.ExistsByEmailAsync(email, ct))
        {
            throw new ConflictException(AuthErrorCodes.EmailAlreadyExists, "Email đã được sử dụng.");
        }

        var now = DateTimeOffset.UtcNow;
        var password = TemporaryPassword.New();
        var user = new User
        {
            Email = email,
            DisplayName = command.DisplayName.Trim(),
            PasswordHash = _passwordHasher.Hash(password),
            TemporaryPasswordExpiresAt = now.Add(TemporaryPassword.Lifetime),
            CreatedAt = now,
            UpdatedAt = now,
        };
        user.AssignRole(command.Role, command.AdminId);   // ghi lại ai cấp (user_roles.assigned_by_user_id)

        await _userRepository.AddAsync(user, ct);

        await _auditLogService.LogAsync(
            AuditEvents.AdminUserCreated,
            command.AdminId,
            command.IpAddress,
            new { targetUserId = user.Id, role = user.Role.ToString(), reason = command.Reason?.Trim() },
            ct);

        var (subject, body) = OtpMessages.AccountCreatedByAdmin(RoleLabel(user.Role), password);
        var sent = await _emailSender.SendAsync(user.Email, subject, body, ct);

        return new CreateAdminUserResult(AdminMapper.ToDto(user), sent);
    }

    private static string RoleLabel(UserRole role) => role switch
    {
        UserRole.Admin => "Quản trị viên",
        UserRole.OpsManager => "Quản lý vận hành",
        UserRole.Staff => "Nhân viên hỗ trợ",
        _ => "Người dùng",
    };
}
