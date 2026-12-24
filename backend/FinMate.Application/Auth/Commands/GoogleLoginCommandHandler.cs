using Microsoft.Extensions.Logging;
using FinMate.Application.Auth.Otp;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentValidation;

namespace FinMate.Application.Auth.Commands;

public class GoogleLoginCommandHandler : IGoogleLoginCommandHandler
{
    private readonly ILogger<GoogleLoginCommandHandler>? _logger;
    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IGoogleTokenVerifier _googleTokenVerifier;
    private readonly ITokenService _tokenService;
    private readonly IAuditLogService _auditLogService;
    private readonly IValidator<GoogleLoginCommand> _validator;
    private readonly IEmailSender? _emailSender;
    private readonly IAccessTokenRevocationStore? _revocation;
    private readonly ICacheService? _cache;

    public GoogleLoginCommandHandler(
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IGoogleTokenVerifier googleTokenVerifier,
        ITokenService tokenService,
        IAuditLogService auditLogService,
        IValidator<GoogleLoginCommand> validator,
        IEmailSender? emailSender = null,
        IAccessTokenRevocationStore? revocation = null,
        ICacheService? cache = null,
        ILogger<GoogleLoginCommandHandler>? logger = null)
    {
        _logger = logger;
        _cache = cache;
        _revocation = revocation;
        _emailSender = emailSender;
        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _googleTokenVerifier = googleTokenVerifier;
        _tokenService = tokenService;
        _auditLogService = auditLogService;
        _validator = validator;
    }

    public async Task<AuthResultDto> HandleAsync(GoogleLoginCommand command, CancellationToken ct = default)
    {
        await _validator.ValidateAndThrowAsync(command, ct);

        var googleUser = await _googleTokenVerifier.VerifyAsync(command.IdToken, ct);
        if (googleUser is null || !googleUser.EmailVerified)
        {
            throw new AuthenticationException(AuthErrorCodes.TokenInvalid, "Google ID token không hợp lệ.");
        }

        var user = await ResolveUserAsync(googleUser, ct);

        if (user.IsLocked)
        {
            await _auditLogService.LogAsync(AuditEvents.LoginFailed, user.Id, command.IpAddress, ct: ct);
            throw new AuthenticationException(AuthErrorCodes.AccountLocked, "Tài khoản đã bị khóa.");
        }

        var accessToken = _tokenService.GenerateAccessToken(user);
        var refresh = _tokenService.GenerateRefreshToken();

        await _refreshTokenRepository.AddAsync(new RefreshToken
        {
            UserId = user.Id,
            TokenHash = refresh.TokenHash,
            ExpiresAt = refresh.ExpiresAt,
            CreatedAt = DateTimeOffset.UtcNow,
        }, ct);

        await _auditLogService.LogAsync(AuditEvents.GoogleLoginSuccess, user.Id, command.IpAddress, ct: ct);

        return new AuthResultDto(accessToken, refresh.RawToken, refresh.ExpiresAt, user.TemporaryPasswordExpiresAt is not null);
    }

    private async Task<User> ResolveUserAsync(GoogleUserInfo googleUser, CancellationToken ct)
    {
        // Không cần dọn gì ở nhánh này (review PR #50): liên kết Google chỉ được lưu cùng transaction với việc xoá mật khẩu chưa xác minh và
        // thu hồi phiên (nhánh dưới). Đã có google_id nghĩa là phần dọn đó đã commit.
        var byGoogleId = await _userRepository.GetByGoogleIdAsync(googleUser.Sub, ct);
        if (byGoogleId is not null)
        {
            return byGoogleId;
        }

        var byEmail = await _userRepository.GetByEmailAsync(googleUser.Email, ct);
        if (byEmail is not null)
        {
            // Account already exists via email/password — Google has verified ownership of this
            // email, so it's safe to auto-link rather than forcing a separate manual-link flow.
            //
            // Review PR #48 (G1): email chưa xác minh nghĩa là mật khẩu trên tài khoản này do một người chưa từng chứng minh sở hữu email đặt,
            // có thể là kẻ đăng ký trước bằng email của nạn nhân. Người vừa qua Google mới là chủ email: xoá mật khẩu đó và mọi phiên nó mở.
            var unverifiedPasswordRemoved = byEmail.EmailVerifiedAt is null && byEmail.PasswordHash is not null;

            // Review PR #50: gắn google_id, xác minh email, xoá mật khẩu, thu hồi phiên và hai dòng audit nằm trong MỘT transaction. Hỏng ở
            // bất kỳ bước nào (kể cả request bị huỷ) thì rollback hết và chưa có liên kết, nên lần đăng nhập Google sau đi lại đúng nhánh này
            // và dọn lại từ đầu, thay vì rơi vào nhánh google_id ở trên mà bỏ sót phiên của kẻ đăng ký trước.
            await _userRepository.RunInTransactionAsync(async () =>
            {
                byEmail.GoogleId = googleUser.Sub;
                byEmail.UpdatedAt = DateTimeOffset.UtcNow;
                if (unverifiedPasswordRemoved)
                {
                    byEmail.PasswordHash = null;
                    byEmail.TemporaryPasswordExpiresAt = null;   // hết mật khẩu thì không còn gì để buộc đổi (người được mời vào bằng Google)
                }

                // Google đã xác minh quyền sở hữu email (kiểm ở đầu handler), nên bắt người dùng
                // xác minh lại bằng OTP là bắt họ làm lại đúng việc vừa xong.
                byEmail.EmailVerifiedAt ??= byEmail.UpdatedAt;
                await _userRepository.UpdateAsync(byEmail, ct);
                await _auditLogService.LogAsync(AuditEvents.GoogleLinked, byEmail.Id, ct: ct);

                if (unverifiedPasswordRemoved)
                {
                    // Thu hồi TRƯỚC khi handler phát phiên mới cho chủ email (phiên mới chỉ phát sau commit), nên chỉ phiên cũ bị cắt.
                    await _refreshTokenRepository.RevokeAllForUserAsync(byEmail.Id, ct);
                    await _auditLogService.LogAsync(AuditEvents.GoogleLinkedPasswordRemoved, byEmail.Id, ct: ct);
                }
            }, ct);

            if (unverifiedPasswordRemoved && _revocation is not null)
            {
                // SAU commit (ghi Redis không rollback được) và TRƯỚC khi handler cấp phiên mới: mốc tính theo mili giây nên access token
                // của kẻ đăng ký trước bị chặn ngay, còn phiên mới cấp ngay sau đây cho chủ email vẫn dùng được.
                // CancellationToken.None: liên kết đã commit nên lần đăng nhập Google sau đi nhánh google_id và không thu hồi lại; request bị huỷ
                // đúng lúc này (kho thu hồi nuốt lỗi huỷ) thì access token của kẻ đăng ký trước sống tới hết TTL.
                await _revocation.RevokeAllAsync(byEmail.Id, CancellationToken.None);
            }

            if (unverifiedPasswordRemoved)
            {
                // Mobile handoff 2026-12-02: mật khẩu vừa bị gỡ, nên hasPassword trong hồ sơ đã đệm phải đổi. SAU khi đã thu hồi phiên và không ném
                // lỗi (Greptile PR #56, P1): Redis hỏng ở đây không được bỏ dở việc thu hồi hay làm hỏng lần đăng nhập. Không huỷ giữa chừng.
                await ProfileCache.TryInvalidateAsync(_cache, byEmail.Id, _logger, CancellationToken.None);
            }

            if (unverifiedPasswordRemoved && _emailSender is not null)
            {
                // Chỉ gửi SAU khi liên kết đã commit. Kết quả gửi bị bỏ qua có chủ ý: IEmailSender trả false thay vì ném lỗi.
                // CancellationToken.None: báo bảo mật cho chủ email chỉ có một cơ hội (lần sau không vào nhánh này nữa), không được bỏ dở vì request bị huỷ.
                var (subject, body) = OtpMessages.GoogleLinked();
                await _emailSender.SendAsync(byEmail.Email, subject, body, CancellationToken.None);
            }

            return byEmail;
        }

        var now = DateTimeOffset.UtcNow;
        var newUser = new User
        {
            Email = googleUser.Email,
            PasswordHash = null,
            GoogleId = googleUser.Sub,
            DisplayName = string.IsNullOrWhiteSpace(googleUser.Name) ? googleUser.Email.Split('@')[0] : googleUser.Name,
            Role = UserRole.User,

            // Tài khoản sinh ra từ Google thì email đã xác minh ngay từ đầu.
            EmailVerifiedAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };

        await _userRepository.AddAsync(newUser, ct);
        await _auditLogService.LogAsync(AuditEvents.GoogleRegistered, newUser.Id, ct: ct);
        return newUser;
    }
}
