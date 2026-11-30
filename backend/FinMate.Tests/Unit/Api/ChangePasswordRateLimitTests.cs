using System.Reflection;
using FinMate.API.Controllers;
using FinMate.API.Middleware;
using FluentAssertions;
using Microsoft.AspNetCore.RateLimiting;
using Xunit;

namespace FinMate.Tests.Unit.Api;

/// <summary>
/// Review PR #48 (TP6): đổi mật khẩu kiểm mật khẩu hiện tại nhưng chỉ có hạn mức chung 120/phút. Cầm một access token trộm được (15 phút) là
/// thử được khoảng 1.800 mật khẩu, trúng thì đổi luôn và đẩy chủ tài khoản ra. Phải chịu hạn mức của nhóm xác thực như đăng nhập.
/// </summary>
public class ChangePasswordRateLimitTests
{
    [Fact]
    public void ChangePassword_UsesTheAuthRateLimitPolicy()
    {
        var method = typeof(AuthController).GetMethod(nameof(AuthController.ChangePassword), BindingFlags.Public | BindingFlags.Instance)!;

        method.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName.Should().Be(RateLimitingMiddleware.AuthPolicy);
        method.GetCustomAttribute<EnableRateLimitingAttribute>().Should().NotBeNull();
    }
}
