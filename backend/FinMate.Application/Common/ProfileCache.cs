using FinMate.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace FinMate.Application.Common;

/// <summary>
/// Xoá bộ đệm hồ sơ người dùng (<see cref="CacheKeys.UserProfile"/>) mà KHÔNG BAO GIỜ ném lỗi (Greptile PR #56, P1). Bộ đệm là việc phụ: Redis
/// hỏng đúng lúc này không được bỏ dở bước sau nó (thu hồi phiên, audit) hay làm hỏng một thay đổi đã lưu. Hồ sơ cũ còn trong bộ đệm tối đa
/// <see cref="CacheKeys.UserProfileTtl"/>. Mọi chỗ xoá bộ đệm hồ sơ đi qua đây; ở luồng bảo mật thì gọi SAU cùng, sau khi đã thu hồi phiên.
/// </summary>
public static class ProfileCache
{
    public static async Task TryInvalidateAsync(ICacheService? cache, Guid userId, ILogger? logger, CancellationToken ct = default)
    {
        if (cache is null)
        {
            return;
        }

        try
        {
            await cache.RemoveAsync(CacheKeys.UserProfile(userId), ct);
        }
        catch (Exception ex)
        {
            // Không ghi id người dùng hay khoá (khoá chứa id): chỉ loại lỗi.
            logger?.LogWarning("Profile cache invalidation failed: {ExceptionType}", ex.GetType().Name);
        }
    }
}
