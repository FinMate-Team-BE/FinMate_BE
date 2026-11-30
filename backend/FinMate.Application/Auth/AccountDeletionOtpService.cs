using FinMate.Application.Auth.Otp;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.Auth;

/// <summary>
/// Phase 98 (D17): tài khoản chỉ đăng nhập Google không có mật khẩu để xác nhận xoá, nên xác thực lại bằng OTP email mục đích riêng
/// <see cref="OtpPurpose.AccountDeletion"/>. Tài khoản có mật khẩu vẫn phải dùng mật khẩu (422 ở đây).
/// </summary>
public sealed class AccountDeletionOtpService(IUserRepository users, IOtpService otp, IEmailSender email)
{
    public const string NotNeeded = "ACCOUNT_DELETION_OTP_NOT_NEEDED";
    public const string EmailFailed = "ACCOUNT_DELETION_OTP_EMAIL_FAILED";

    public async Task SendAsync(Guid userId, CancellationToken ct = default)
    {
        var user = await users.GetByIdAsync(userId, ct) ?? throw new NotFoundException("User", userId);
        if (user.PasswordHash is not null)
        {
            throw new BusinessRuleException(NotNeeded, "Tài khoản có mật khẩu: hãy xác nhận xoá bằng mật khẩu.");
        }

        var issued = await otp.IssueAsync(user.Email, OtpPurpose.AccountDeletion, ct);
        if (!issued.Issued)
        {
            return;   // đang trong thời gian chờ gửi lại: mã cũ vẫn dùng được
        }

        var (subject, body) = OtpMessages.AccountDeletion(issued.Code!);
        if (!await email.SendAsync(user.Email, subject, body, ct))
        {
            await otp.ClearCooldownAsync(user.Email, OtpPurpose.AccountDeletion, ct);
            throw new BusinessRuleException(EmailFailed, "Không gửi được email chứa mã. Vui lòng thử lại sau ít phút.");
        }
    }
}
