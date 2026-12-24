using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Domain.Entities;
using FluentValidation;

namespace FinMate.Application.Auth.Commands;

public class LoginCommandHandler : ILoginCommandHandler
{
    private readonly IUserRepository _userRepository;
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IPasswordHasher _passwordHasher;
    private readonly ITokenService _tokenService;
    private readonly IAuditLogService _auditLogService;
    private readonly IValidator<LoginCommand> _validator;
    private readonly bool _requireEmailVerification;

    public LoginCommandHandler(
        IUserRepository userRepository,
        IRefreshTokenRepository refreshTokenRepository,
        IPasswordHasher passwordHasher,
        ITokenService tokenService,
        IAuditLogService auditLogService,
        AuthOptions authOptions,
        IValidator<LoginCommand> validator)
    {
        _requireEmailVerification = authOptions.RequireEmailVerification;
        _userRepository = userRepository;
        _refreshTokenRepository = refreshTokenRepository;
        _passwordHasher = passwordHasher;
        _tokenService = tokenService;
        _auditLogService = auditLogService;
        _validator = validator;
    }

    /// <summary>
    /// Review PR #48 (TP1): BCrypt cost 12 (cùng work factor với <c>BCryptPasswordHasher</c>) của một chuỗi ngẫu nhiên đã vứt đi, không ai biết
    /// mật khẩu gốc. Chỉ dùng để mọi lần đăng nhập sai đều trả giá của đúng một lần BCrypt. Đổi work factor thì sinh lại hash này.
    /// </summary>
    internal const string DummyHash = "$2a$12$bwbGnV47Yl0oSVDs3w8keuY9rkp91BRGcqnr7e4bvPIfPHTOa570S";

    public async Task<AuthResultDto> HandleAsync(LoginCommand command, CancellationToken ct = default)
    {
        await _validator.ValidateAndThrowAsync(command, ct);

        var user = await _userRepository.GetByEmailAsync(command.Email, ct);

        // Review PR #48 (TP1): luôn trả giá của đúng một lần BCrypt, kể cả khi không có tài khoản hoặc tài khoản chỉ đăng nhập Google.
        // Không có hash thật thì so với một hash giả cùng work factor: trả lời nhanh hơn là cho biết email nào có tài khoản dùng mật khẩu.
        bool passwordMatches;
        if (user?.PasswordHash is { } hash)
        {
            passwordMatches = _passwordHasher.Verify(command.Password, hash);
        }
        else
        {
            _ = _passwordHasher.Verify(command.Password, DummyHash);
            passwordMatches = false;
        }

        if (user is null || !passwordMatches)
        {
            await _auditLogService.LogAsync(
                AuditEvents.LoginFailed, user?.Id, command.IpAddress, new { command.Email }, ct);
            throw new AuthenticationException(AuthErrorCodes.InvalidCredentials, "Email hoặc mật khẩu không đúng.");
        }

        // Chỉ kiểm sau khi mật khẩu đã khớp, để không lộ email nào đang chờ mật khẩu tạm.
        if (user.TemporaryPasswordExpiresAt is { } temporaryUntil)
        {
            if (temporaryUntil <= DateTimeOffset.UtcNow)
            {
                await _auditLogService.LogAsync(
                    AuditEvents.LoginFailed, user.Id, command.IpAddress, new { reason = "temporary_password_expired" }, ct);
                throw new AuthenticationException(
                    AuthErrorCodes.TemporaryPasswordExpired, "Mật khẩu tạm đã hết hạn. Hãy chọn \"Quên mật khẩu\" để đặt mật khẩu mới.");
            }

            // Mật khẩu tạm chỉ nằm trong email gửi tới địa chỉ này, nên dùng được nó là đã chứng minh sở hữu email.
            if (user.EmailVerifiedAt is null)
            {
                user.EmailVerifiedAt = user.UpdatedAt = DateTimeOffset.UtcNow;
                await _userRepository.UpdateAsync(user, ct);
            }
        }

        if (_requireEmailVerification && user.EmailVerifiedAt is null)
        {
            await _auditLogService.LogAsync(
                AuditEvents.LoginFailed, user.Id, command.IpAddress, new { reason = "email_not_verified" }, ct);
            throw new AuthenticationException(
                AuthErrorCodes.EmailNotVerified,
                "Email chưa được xác minh. Vui lòng kiểm tra hộp thư để lấy mã xác minh.");
        }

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

        await _auditLogService.LogAsync(AuditEvents.LoginSuccess, user.Id, command.IpAddress, ct: ct);

        return new AuthResultDto(accessToken, refresh.RawToken, refresh.ExpiresAt, user.TemporaryPasswordExpiresAt is not null);
    }
}
