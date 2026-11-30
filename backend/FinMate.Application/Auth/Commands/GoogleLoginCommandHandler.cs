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
    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IGoogleTokenVerifier _googleTokenVerifier;
    private readonly ITokenService _tokenService;
    private readonly IAuditLogService _auditLogService;
    private readonly IValidator<GoogleLoginCommand> _validator;
    private readonly IEmailSender? _emailSender;

    public GoogleLoginCommandHandler(
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IGoogleTokenVerifier googleTokenVerifier,
        ITokenService tokenService,
        IAuditLogService auditLogService,
        IValidator<GoogleLoginCommand> validator,
        IEmailSender? emailSender = null)
    {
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

        return new AuthResultDto(accessToken, refresh.RawToken, refresh.ExpiresAt);
    }

    private async Task<User> ResolveUserAsync(GoogleUserInfo googleUser, CancellationToken ct)
    {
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
            byEmail.GoogleId = googleUser.Sub;
            byEmail.UpdatedAt = DateTimeOffset.UtcNow;

            // Review PR #48 (G1): email chưa xác minh nghĩa là mật khẩu trên tài khoản này do một người chưa từng chứng minh sở hữu email đặt,
            // có thể là kẻ đăng ký trước bằng email của nạn nhân. Người vừa qua Google mới là chủ email: xoá mật khẩu đó và mọi phiên nó mở.
            var unverifiedPasswordRemoved = byEmail.EmailVerifiedAt is null && byEmail.PasswordHash is not null;
            if (unverifiedPasswordRemoved)
            {
                byEmail.PasswordHash = null;
            }

            // Google đã xác minh quyền sở hữu email (kiểm ở đầu handler), nên bắt người dùng
            // xác minh lại bằng OTP là bắt họ làm lại đúng việc vừa xong.
            byEmail.EmailVerifiedAt ??= byEmail.UpdatedAt;
            await _userRepository.UpdateAsync(byEmail, ct);
            await _auditLogService.LogAsync(AuditEvents.GoogleLinked, byEmail.Id, ct: ct);

            if (unverifiedPasswordRemoved)
            {
                // Thu hồi TRƯỚC khi handler phát phiên mới cho chủ email, nên chỉ phiên của kẻ đăng ký trước bị cắt.
                await _refreshTokenRepository.RevokeAllForUserAsync(byEmail.Id, ct);
                await _auditLogService.LogAsync(AuditEvents.GoogleLinkedPasswordRemoved, byEmail.Id, ct: ct);
                if (_emailSender is not null)
                {
                    // Kết quả gửi bị bỏ qua có chủ ý: liên kết đã lưu; IEmailSender trả false thay vì ném lỗi.
                    var (subject, body) = OtpMessages.GoogleLinked();
                    await _emailSender.SendAsync(byEmail.Email, subject, body, ct);
                }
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
