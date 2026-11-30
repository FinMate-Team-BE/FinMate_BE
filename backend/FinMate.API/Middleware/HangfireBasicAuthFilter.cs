using System.Text;
using Hangfire.Dashboard;

namespace FinMate.API.Middleware;

public class HangfireBasicAuthFilter : IDashboardAuthorizationFilter
{
    private readonly string? _user;
    private readonly string? _pass;

    public HangfireBasicAuthFilter(string? user, string? pass)
    {
        _user = user;
        _pass = pass;
    }

    public bool Authorize(DashboardContext context)
    {
        var httpContext = context.GetHttpContext();
        var header = httpContext.Request.Headers["Authorization"].ToString();
        if (!CheckCredentials(header, _user, _pass))
        {
            httpContext.Response.Headers["WWW-Authenticate"] = "Basic";
            return false;
        }

        return true;
    }

    /// <summary>
    /// Review PR #48 (G13): base64 hỏng trả false (trước đây ném lỗi, ra 500), và so cả tên lẫn mật khẩu theo thời gian hằng định trên SHA-256
    /// của hai vế, để độ dài và vị trí ký tự sai đầu tiên không lộ qua thời gian phản hồi.
    /// </summary>
    internal static bool CheckCredentials(string? header, string? user, string? pass)
    {
        if (string.IsNullOrWhiteSpace(user) || string.IsNullOrWhiteSpace(pass))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(header) || !header.StartsWith("Basic ", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var encoded = header["Basic ".Length..].Trim();
        var buffer = new byte[(encoded.Length * 3 / 4) + 3];
        if (!Convert.TryFromBase64String(encoded, buffer, out var written))
        {
            return false;
        }

        var parts = Encoding.UTF8.GetString(buffer, 0, written).Split(':', 2);
        if (parts.Length != 2)
        {
            return false;
        }

        // Không dừng sớm ở vế đầu: cả hai lần so luôn chạy.
        var userMatches = SameSecret(parts[0], user);
        var passMatches = SameSecret(parts[1], pass);
        return userMatches & passMatches;
    }

    private static bool SameSecret(string given, string expected)
        => System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(given)),
            System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(expected)));

    /// <summary>
    /// Quyết định 4 của review PR #48: dashboard (xem, chạy lại, xoá job) chỉ được map khi Development hoặc <c>HANGFIRE_DASHBOARD_ENABLED=true</c>.
    /// Ngoài hai trường hợp đó <c>/hangfire</c> không tồn tại; khi bật vẫn có basic auth.
    /// </summary>
    internal static bool ShouldMapDashboard(bool isDevelopment, Microsoft.Extensions.Configuration.IConfiguration configuration)
        => isDevelopment || (bool.TryParse(configuration["HANGFIRE_DASHBOARD_ENABLED"], out var enabled) && enabled);
}
