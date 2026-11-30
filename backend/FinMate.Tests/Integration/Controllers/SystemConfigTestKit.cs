using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Đổi cấu hình hệ thống trong test tích hợp qua đúng đường admin lưu (có phiên bản), rồi bỏ bản đệm để request kế tiếp thấy ngay.</summary>
public static class SystemConfigTestKit
{
    public static async Task UpdateAsync(WebApplicationFactory<FinMate.API.Program> factory, Func<SystemConfigDocument, SystemConfigDocument> change, string note)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var adminId = await db.Users.Where(u => u.RoleAssignment!.RoleId == UserRole.Admin).Select(u => u.Id).FirstAsync();
        var config = scope.ServiceProvider.GetRequiredService<ISystemConfigService>();
        var current = await config.GetActiveAsync();
        await config.SaveAsync(adminId, null, current.Version, change(current.Content), note);
        scope.ServiceProvider.GetRequiredService<ISystemConfigProvider>().Invalidate();
    }

    public static Task SetNotificationAutoCommitAsync(WebApplicationFactory<FinMate.API.Program> factory, bool enabled)
        => UpdateAsync(factory, d => d with { Features = d.Features with { NotificationAutoCommit = enabled } }, "thử tự ghi giao dịch");
}
