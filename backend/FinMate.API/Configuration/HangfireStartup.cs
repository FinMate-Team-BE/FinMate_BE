using Hangfire;
using Microsoft.Extensions.DependencyInjection;

namespace FinMate.API.Configuration;

/// <summary>
/// <c>RecurringJob.AddOrUpdate</c> và <c>JobStorage.Current</c> là API tĩnh: chúng chỉ dùng được sau khi <see cref="JobStorage"/> đã được dựng từ DI
/// (việc dựng đó mới gán <c>JobStorage.Current</c>). Trước đây <c>UseHangfireDashboard</c> làm việc đó như một tác dụng phụ; từ review PR #48 dashboard
/// chỉ được map ở Development hoặc khi <c>HANGFIRE_DASHBOARD_ENABLED=true</c>, nên ở Production backend sập ngay ở lần đăng ký job đầu tiên
/// ("Current JobStorage instance has not been initialized yet"). Gọi hàm này một lần, TRƯỚC mọi <c>RecurringJob.*</c>.
/// </summary>
internal static class HangfireStartup
{
    internal static void EnsureStorage(IServiceProvider services)
        => _ = services.GetRequiredService<JobStorage>();
}
