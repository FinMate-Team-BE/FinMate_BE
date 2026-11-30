using FinMate.Application.Groups;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Auth.Commands;

public class DeleteAccountCommandHandler : IDeleteAccountCommandHandler
{
    private readonly IUserRepository _userRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IDataDeletionRequestRepository _dataDeletionRequestRepository;
    private readonly IAuditLogService _auditLogService;
    private readonly IDataSubjectRequestLedger _ledger;
    private readonly IGroupOwnershipHandover? _groupHandover;
    private readonly ISupportRepository? _support;
    private readonly IOpsNotificationService? _opsNotifications;
    private readonly IPersonalDataExportRepository? _exports;
    private readonly IOtpService? _otp;
    private readonly IEmailSender? _email;
    private readonly IAccessTokenRevocationStore? _revocation;

    public DeleteAccountCommandHandler(
        IUserRepository userRepository,
        IPasswordHasher passwordHasher,
        IRefreshTokenRepository refreshTokenRepository,
        IDataDeletionRequestRepository dataDeletionRequestRepository,
        IAuditLogService auditLogService,
        IDataSubjectRequestLedger ledger,
        IGroupOwnershipHandover? groupHandover = null,
        ISupportRepository? support = null,
        IOpsNotificationService? opsNotifications = null,
        IPersonalDataExportRepository? exports = null,
        IOtpService? otp = null,
        IEmailSender? email = null,
        IAccessTokenRevocationStore? revocation = null)
    {
        _revocation = revocation;
        _opsNotifications = opsNotifications;
        _otp = otp;
        _email = email;
        _support = support;
        _exports = exports;
        _userRepository = userRepository;
        _passwordHasher = passwordHasher;
        _refreshTokenRepository = refreshTokenRepository;
        _dataDeletionRequestRepository = dataDeletionRequestRepository;
        _auditLogService = auditLogService;
        _ledger = ledger;
        _groupHandover = groupHandover;
    }

    public async Task<DeleteAccountResult> HandleAsync(DeleteAccountCommand command, CancellationToken ct = default)
    {
        var user = await _userRepository.GetByIdAsync(command.UserId, ct)
            ?? throw new NotFoundException("User", command.UserId);

        await VerifyIdentityAsync(user, command, ct);

        // Phase 91 (S5): gói dữ liệu đang dựng sẽ không tải được sau khi xin xoá (không đăng nhập được nữa), nên chờ nó xong trước.
        if (_exports is not null && await _exports.HasActiveAsync(user.Id, ct))
        {
            throw new ConflictException(DataExportErrorCodes.InProgress,
                "Gói dữ liệu của bạn đang được tạo. Hãy chờ tải về xong rồi mới xoá tài khoản.");
        }

        // Trước khi khóa tài khoản: hỏng ở đây thì chưa có gì thay đổi và người dùng thử lại được.
        if (_groupHandover is not null)
        {
            await _groupHandover.HandOverAsync(user.Id, ct);
        }

        var now = DateTimeOffset.UtcNow;

        // Phase 98 (S1, S3): lịch xoá cứng theo cấu hình dataRequests; yêu cầu, dòng sổ và deleted_at vào DB trong một lần lưu (UpdateAsync).
        var deletion = new DataDeletionRequest { Id = Guid.NewGuid(), UserId = user.Id, RequestedAt = now };
        var completeDueAt = await _ledger.RecordErasureAsync(deletion, now, ct);
        _dataDeletionRequestRepository.Add(deletion);

        user.DeletedAt = now;
        user.UpdatedAt = now;
        await _userRepository.UpdateAsync(user, ct);

        await _refreshTokenRepository.RevokeAllForUserAsync(user.Id, ct);
        if (_revocation is not null)
        {
            await _revocation.RevokeAllAsync(user.Id, ct);
        }

        // Họ không đăng nhập được nữa nên không tự thu hồi được; hủy yêu cầu xóa sau đó cũng không làm quyền cũ sống lại.
        if (_support is not null)
        {
            await _support.EndGrantsForRequesterAsync(user.Id, now, ct);
        }

        await _auditLogService.LogAsync(AuditEvents.AccountDeletionRequested, user.Id, ct: ct);

        // Hàng đợi xóa dữ liệu nằm dưới /admin nên chỉ người có ManageSystem được báo. Không có tên hay email: mở trang chi tiết mới thấy.
        if (_opsNotifications is not null)
        {
            await _opsNotifications.NotifyCapabilityAsync(
                OpsNotificationType.DataDeletionRequested,
                OpsCapability.ManageSystem,
                "Có yêu cầu xóa dữ liệu mới",
                "Một khách vừa yêu cầu xóa tài khoản và dữ liệu. Xem hàng đợi xóa dữ liệu.",
                "DataDeletionRequest",
                deletion.Id,
                new[] { user.Id },
                ct);
        }

        await SendReceiptAsync(user.Email, deletion.ScheduledHardDeleteAt, completeDueAt, ct);
        return new DeleteAccountResult(deletion.ScheduledHardDeleteAt, completeDueAt);
    }

    /// <summary>Có mật khẩu → bắt buộc mật khẩu. Không có (chỉ Google) → bắt buộc OTP email mục đích <see cref="OtpPurpose.AccountDeletion"/> (D17).</summary>
    private async Task VerifyIdentityAsync(User user, DeleteAccountCommand command, CancellationToken ct)
    {
        if (user.PasswordHash is not null)
        {
            if (string.IsNullOrEmpty(command.Password) || !_passwordHasher.Verify(command.Password, user.PasswordHash))
            {
                throw new AuthenticationException(AuthErrorCodes.InvalidCredentials, "Mật khẩu không đúng.");
            }

            return;
        }

        var result = _otp is null || string.IsNullOrWhiteSpace(command.Otp)
            ? OtpVerifyResult.Invalid
            : await _otp.VerifyAsync(user.Email, OtpPurpose.AccountDeletion, command.Otp.Trim(), ct);
        if (result == OtpVerifyResult.Locked)
        {
            throw VerifyEmailCommandHandler.Failure(result);
        }

        if (result != OtpVerifyResult.Valid)
        {
            throw new AuthenticationException(AuthErrorCodes.InvalidCredentials, "Mã xác nhận không đúng hoặc đã hết hạn.");
        }
    }

    /// <summary>Họ không vào app được nữa nên email là nơi duy nhất thấy ngày xoá. Gửi hỏng không làm hỏng yêu cầu đã lưu.</summary>
    private async Task SendReceiptAsync(string email, DateTimeOffset scheduledHardDeleteAt, DateTimeOffset completeDueAt, CancellationToken ct)
    {
        if (_email is null)
        {
            return;
        }

        // Kết quả gửi bị bỏ qua có chủ ý: yêu cầu đã lưu, lịch nằm trong DB và hàng chờ; IEmailSender trả false thay vì ném lỗi.
        var (subject, body) = OtpMessages.AccountDeletionReceived(scheduledHardDeleteAt, completeDueAt);
        await _email.SendAsync(email, subject, body, ct);
    }
}
