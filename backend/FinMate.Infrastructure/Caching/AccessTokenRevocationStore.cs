using FinMate.Application.Common.Interfaces;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.Caching;

public class AccessTokenRevocationStore : IAccessTokenRevocationStore
{
    private readonly ICacheService _cache;
    private readonly TimeSpan _ttl;
    private readonly ILogger<AccessTokenRevocationStore> _logger;
    private readonly TimeProvider _clock;

    public AccessTokenRevocationStore(
        ICacheService cache,
        IConfiguration configuration,
        ILogger<AccessTokenRevocationStore> logger,
        TimeProvider? clock = null)
    {
        _cache = cache;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
        // Dư một phút để token cấp sát giây cuối vẫn nằm trong thời hạn lưu mốc.
        _ttl = TimeSpan.FromMinutes(int.Parse(configuration["JWT_ACCESS_TTL_MINUTES"] ?? "15") + 1);
    }

    // Khoá mới cho mốc tính bằng mili giây. Bản trước lưu mốc bằng GIÂY ở "auth:revoked-before:{id}"; đọc nhầm khoá đó thành mili giây thì
    // mọi token đều "cấp sau mốc". Tách khoá thì mốc cũ chỉ bị bỏ qua (tối đa một TTL quanh lần triển khai).
    private static string Key(Guid userId) => $"auth:revoked-before-ms:{userId}";

    public async Task RevokeAllAsync(Guid userId, CancellationToken ct = default)
    {
        // Token cấp TRƯỚC thời điểm này (mili giây) bị thu hồi; token cấp từ thời điểm này trở đi, kể cả trong cùng request, vẫn hợp lệ.
        var mark = _clock.GetUtcNow().ToUnixTimeMilliseconds();
        try
        {
            await _cache.SetAsync(Key(userId), mark, _ttl, ct);
        }
        catch (Exception ex)
        {
            // Không để lỗi Redis làm hỏng lệnh đã ghi DB (khóa, hạ quyền, đổi mật khẩu...); chỉ ghi loại lỗi, không ghi gì khác.
            _logger.LogWarning("Could not record access token revocation ({ErrorType}).", ex.GetType().Name);
        }
    }

    public async Task<bool> IsRevokedAsync(Guid userId, AccessTokenIssuedAt issuedAt, CancellationToken ct = default)
    {
        try
        {
            var mark = await _cache.GetAsync<long?>(Key(userId), ct);
            if (mark is null)
            {
                return false;
            }

            if (issuedAt.UnixMilliseconds is { } ms)
            {
                return ms < mark.Value;
            }

            // Token cấp trước khi có iat_ms: chỉ biết giây, nên thu hồi mọi token cấp tới hết giây của mốc (đúng quy tắc cũ).
            // Không có cả iat thì không so được: thu hồi, tối đa mất một TTL.
            return issuedAt.UnixSeconds is not { } seconds || seconds <= mark.Value / 1000;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Could not check access token revocation ({ErrorType}); allowing.", ex.GetType().Name);
            return false;
        }
    }
}
