using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;

namespace FinMate.API.Middleware;

/// <summary>
/// Người còn dùng mật khẩu tạm chỉ được đổi mật khẩu (và đăng xuất, gia hạn phiên, làm bước OTP nội bộ). Chặn ở máy chủ vì mật khẩu tạm nằm
/// trong hộp thư: app cũ hay lời gọi thẳng vào API cũng không được dùng gì bằng nó. Đứng SAU xác thực.
/// </summary>
public class PasswordChangeRequiredMiddleware
{
    private static readonly string[] Allowed =
    [
        "/api/v1/auth/change-password", "/api/v1/auth/logout", "/api/v1/auth/logout-all", "/api/v1/auth/refresh", "/api/v1/auth/login",
        "/api/v1/auth/google", "/api/v1/auth/forgot-password", "/api/v1/auth/reset-password", "/api/v1/ops/auth", "/api/v1/app-config", "/health",
    ];

    private static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    private readonly RequestDelegate _next;

    public PasswordChangeRequiredMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.User.HasClaim(c => c.Type == AccessTokenClaims.PasswordChangeRequired)
            || Allowed.Any(path => context.Request.Path.StartsWithSegments(path, StringComparison.OrdinalIgnoreCase)))
        {
            await _next(context);
            return;
        }

        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        context.Response.ContentType = "application/json";
        var body = ApiResponse<object>.Fail(new ApiError(
            AuthErrorCodes.PasswordChangeRequired, "Bạn cần đổi mật khẩu tạm trước khi dùng tiếp.", null));
        await context.Response.WriteAsync(JsonSerializer.Serialize(body, Json));
    }
}
