using System.Globalization;
using System.Security.Claims;

namespace FinMate.Application.Common.Interfaces;

/// <summary>
/// Đánh dấu "mọi access token của người này cấp đến giờ đều vô hiệu". Access token là JWT không
/// tra DB mỗi request, nên khóa tài khoản, hạ quyền, đổi mật khẩu hay đăng xuất mọi thiết bị không đuổi được phiên đang cầm
/// (tối đa <c>JWT_ACCESS_TTL_MINUTES</c>); kho này đóng cửa sổ đó mà không thêm truy vấn DB.
///
/// Mốc tính theo MILI GIÂY và so với claim <see cref="AccessTokenClaims.IssuedAtMilliseconds"/>: token cấp sau lệnh thu hồi vẫn dùng được
/// kể cả trong cùng giây, nên luồng thu hồi rồi cấp phiên mới trong một request (đổi mật khẩu, liên kết Google) không tự chặn mình.
/// Chỉ giữ mốc trong thời gian bằng TTL access token (sau đó mọi token cũ đã tự hết hạn).
/// Lỗi kho (Redis sập) không được làm sập request: kiểm tra thì coi như chưa thu hồi, đánh dấu
/// thì bỏ qua; DB vẫn là nguồn sự thật vì refresh token đã bị thu hồi riêng.
/// </summary>
public interface IAccessTokenRevocationStore
{
    /// <summary>Vô hiệu mọi access token đã cấp cho <paramref name="userId"/> trước thời điểm hiện tại (mili giây).</summary>
    Task RevokeAllAsync(Guid userId, CancellationToken ct = default);

    Task<bool> IsRevokedAsync(Guid userId, AccessTokenIssuedAt issuedAt, CancellationToken ct = default);
}

public static class AccessTokenClaims
{
    /// <summary>Thời điểm cấp token, Unix mili giây. Claim chuẩn <c>iat</c> chỉ có độ phân giải giây.</summary>
    public const string IssuedAtMilliseconds = "iat_ms";

    public const string IssuedAt = "iat";

    /// <summary>Có claim này = đang dùng mật khẩu tạm, chỉ được đổi mật khẩu (PasswordChangeRequiredMiddleware).</summary>
    public const string PasswordChangeRequired = "pwd_change";
}

/// <summary>Thời điểm cấp đọc từ token: mili giây nếu có claim <c>iat_ms</c>, nếu không thì chỉ còn giây của <c>iat</c> (token cấp trước khi có claim mới).</summary>
public readonly record struct AccessTokenIssuedAt(long? UnixMilliseconds, long? UnixSeconds)
{
    public static AccessTokenIssuedAt Unknown => new(null, null);

    public static AccessTokenIssuedAt From(IEnumerable<Claim> claims)
    {
        long? ms = null, seconds = null;
        foreach (var claim in claims)
        {
            if (claim.Type == AccessTokenClaims.IssuedAtMilliseconds && long.TryParse(claim.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedMs))
            {
                ms = parsedMs;
            }
            else if (claim.Type == AccessTokenClaims.IssuedAt && long.TryParse(claim.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsedSeconds))
            {
                seconds = parsedSeconds;
            }
        }

        return new AccessTokenIssuedAt(ms, seconds);
    }
}
