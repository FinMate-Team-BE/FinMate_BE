using FinMate.Domain.Enums;

namespace FinMate.Application.Admin.Commands;

/// <param name="AdminId">Lấy từ JWT claims, không bao giờ từ body — CONVENTIONS.md §6.2.</param>
/// <param name="Role">Vai trò của tài khoản mới (Người dùng, Nhân viên, Quản lý vận hành hoặc Quản trị viên).</param>
public record CreateAdminUserCommand(
    Guid AdminId,
    string Email,
    string DisplayName,
    UserRole Role,
    string? Reason,
    string? IpAddress);

/// <param name="InvitationEmailSent">False khi nhà cung cấp email lỗi: tài khoản vẫn được tạo, admin báo người đó tự bấm "Quên mật khẩu".</param>
public record CreateAdminUserResult(Common.Models.AdminUserDto User, bool InvitationEmailSent);
