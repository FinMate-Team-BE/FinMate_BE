namespace FinMate.Application.Auth.GoogleOAuth;

/// <param name="MobileDeepLink">
/// Nơi callback trả người dùng về, ví dụ <c>finmate://auth</c>. TRỐNG = chế độ thử: callback
/// hiện mã bàn giao ra một trang HTML, để kiểm chứng được toàn bộ luồng bằng trình duyệt máy
/// tính mà không cần app đã dựng xong.
/// </param>
/// <param name="WebFlowEnabled">
/// Review PR #48 (G3): cờ <c>GOOGLE_WEB_FLOW_ENABLED</c>, mặc định tắt. <c>state</c> chưa gắn với trình duyệt đã bắt đầu luồng (login CSRF)
/// và app chỉ dùng đường native, nên ba endpoint trình duyệt trả 404 khi cờ tắt, kể cả khi đã có client secret.
/// </param>
public record GoogleOAuthOptions(
    bool Enabled,
    string ClientId,
    string RedirectUri,
    string? MobileDeepLink,
    bool WebFlowEnabled = false);
