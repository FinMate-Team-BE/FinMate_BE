using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Auth.Commands;

public class RefreshTokenCommandHandler : IRefreshTokenCommandHandler
{
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IUserRepository _userRepository;
    private readonly ITokenService _tokenService;
    private readonly IAuditLogService _auditLogService;
    private readonly IAccessTokenRevocationStore? _revocation;

    public RefreshTokenCommandHandler(
        IRefreshTokenRepository refreshTokenRepository,
        IUserRepository userRepository,
        ITokenService tokenService,
        IAuditLogService auditLogService,
        IAccessTokenRevocationStore? revocation = null)
    {
        _revocation = revocation;
        _refreshTokenRepository = refreshTokenRepository;
        _userRepository = userRepository;
        _tokenService = tokenService;
        _auditLogService = auditLogService;
    }

    public async Task<AuthResultDto> HandleAsync(RefreshTokenCommand command, CancellationToken ct = default)
    {
        var tokenHash = _tokenService.HashToken(command.RefreshToken);
        var existing = await _refreshTokenRepository.GetByTokenHashAsync(tokenHash, ct);

        if (existing is null)
        {
            throw new AuthenticationException(AuthErrorCodes.TokenInvalid, "Refresh token không hợp lệ.");
        }

        if (existing.RevokedAt is not null)
        {
            // ReplacedByTokenHash chỉ được đặt khi RotateAsync thực sự xoay token (xem RefreshTokenRepository.RotateAsync).
            // Có giá trị đó nghĩa là token này đã bị dùng để đổi lấy token mới trước đây — ai đó đang trình lại một token
            // đã bị thay thế, tức token bị lộ. Null nghĩa là bị thu hồi vì lý do khác (đăng xuất mọi thiết bị, đổi mật
            // khẩu, xóa tài khoản) — hợp lệ và chủ động từ người dùng, không phải tấn công.
            if (existing.ReplacedByTokenHash is not null)
            {
                await RevokeEverySessionAsync(existing.UserId);
                await _auditLogService.LogAsync(
                    AuditEvents.TokenReuseDetected, existing.UserId, command.IpAddress, ct: CancellationToken.None);
                throw new AuthenticationException(AuthErrorCodes.TokenReuseDetected, "Refresh token đã bị sử dụng lại.");
            }

            throw new AuthenticationException(AuthErrorCodes.TokenInvalid, "Refresh token không hợp lệ.");
        }

        if (existing.ExpiresAt <= DateTimeOffset.UtcNow)
        {
            throw new AuthenticationException(AuthErrorCodes.TokenExpired, "Refresh token đã hết hạn.");
        }

        var user = await _userRepository.GetByIdAsync(existing.UserId, ct)
            ?? throw new AuthenticationException(AuthErrorCodes.TokenInvalid, "Refresh token không hợp lệ.");

        // Review PR #48 (G2): khoá tài khoản thu hồi mọi token, nhưng một refresh đang chạy đúng lúc đó vẫn chèn được token mới sau lượt thu hồi.
        // Kiểm ở đây để token sót lại không gia hạn được nữa.
        if (user.IsLocked)
        {
            throw new AuthenticationException(AuthErrorCodes.AccountLocked, "Tài khoản đã bị khóa.");
        }

        // Gia hạn không phải nhập lại mã, nhưng không vượt quá thời hạn tính từ lần nhập thật.
        var now = DateTimeOffset.UtcNow;
        var opsVerified = user.Role.IsInternal() && OpsTwoFactorRules.IsStillVerified(existing.OpsVerifiedAt, now);
        var accessToken = opsVerified ? _tokenService.GenerateAccessToken(user, opsVerified: true) : _tokenService.GenerateAccessToken(user);
        var newRefresh = _tokenService.GenerateRefreshToken();

        var newToken = new RefreshToken
        {
            UserId = user.Id,
            TokenHash = newRefresh.TokenHash,
            ExpiresAt = newRefresh.ExpiresAt,
            CreatedAt = now,
            OpsVerifiedAt = opsVerified ? existing.OpsVerifiedAt : null,
        };

        if (!await _refreshTokenRepository.RotateAsync(existing, newToken, ct))
        {
            // Một lượt khác vừa đổi chính token này (G2): hai bên cùng cầm một token là dấu hiệu token bị lộ, xử lý như dùng lại.
            await RevokeEverySessionAsync(existing.UserId);
            await _auditLogService.LogAsync(AuditEvents.TokenReuseDetected, existing.UserId, command.IpAddress, ct: CancellationToken.None);
            throw new AuthenticationException(AuthErrorCodes.TokenReuseDetected, "Refresh token đã bị sử dụng lại.");
        }

        return new AuthResultDto(accessToken, newRefresh.RawToken, newRefresh.ExpiresAt, user.TemporaryPasswordExpiresAt is not null);
    }

    /// <summary>Token bị lộ: kẻ cầm bản sao có thể đã đổi được access token, nên thu hồi cả access token đang sống, không chỉ refresh token.</summary>
    private async Task RevokeEverySessionAsync(Guid userId)
    {
        // CancellationToken.None cho cả ba bước (thu hồi DB, mốc access token, rồi audit ở nơi gọi): phản ứng với token bị lộ không được bỏ dở giữa chừng
        // vì request bị huỷ (kho thu hồi nuốt lỗi huỷ nên mốc sẽ mất mà không ai biết). Request đã được trả lỗi; ba bước này ngắn.
        await _refreshTokenRepository.RevokeAllForUserAsync(userId, CancellationToken.None);
        if (_revocation is not null)
        {
            await _revocation.RevokeAllAsync(userId, CancellationToken.None);
        }
    }
}
