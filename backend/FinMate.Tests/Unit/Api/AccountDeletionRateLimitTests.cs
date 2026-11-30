using System.Reflection;
using FinMate.API.Controllers;
using FinMate.API.Middleware;
using FluentAssertions;
using Microsoft.AspNetCore.RateLimiting;
using Xunit;

namespace FinMate.Tests.Unit.Api;

/// <summary>
/// Security review PR #43 (Issue 3): bộ đếm số lần sai của OTP không nguyên tử, nên giới hạn 5 lần sai chỉ giữ được khi endpoint xác minh mã có thêm
/// giới hạn tần suất của nhóm xác thực. <c>DELETE /auth/account</c> (nhận OTP của tài khoản chỉ có Google) phải gắn <c>AuthPolicy</c> như đăng nhập
/// và đặt lại mật khẩu. Bộ test tích hợp nới hạn mức này cho cả tiến trình, nên kiểm bằng attribute.
/// </summary>
public class AccountDeletionRateLimitTests
{
    [Theory]
    [InlineData(nameof(AuthController.DeleteAccount))]
    [InlineData(nameof(AuthController.SendAccountDeletionOtp))]
    public void AccountDeletionEndpoints_UseTheAuthRateLimitPolicy(string action)
    {
        var method = typeof(AuthController).GetMethod(action, BindingFlags.Public | BindingFlags.Instance)!;

        method.GetCustomAttribute<EnableRateLimitingAttribute>()?.PolicyName.Should().Be(RateLimitingMiddleware.AuthPolicy);
        method.GetCustomAttribute<EnableRateLimitingAttribute>().Should().NotBeNull();
    }
}
