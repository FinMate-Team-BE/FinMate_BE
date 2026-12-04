using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.SavingGoals.Commands;

/// <summary>
/// Một quy tắc hạn hoàn thành cho mọi đường đặt hạn MỚI của mục tiêu (tạo, sửa, lệnh chat đổi hạn): ở tương lai, và không xa hơn
/// <see cref="SavingGoalSettings.MaxDeadlineYears"/> năm (cấu hình, không viết cứng). Review PR #61, P2-3.
/// </summary>
public static class SavingGoalDeadlineRule
{
    public const string PastMessage = "Hạn hoàn thành phải ở tương lai.";

    /// <summary>Lỗi của <paramref name="deadline"/>, hoặc null khi hợp lệ.</summary>
    public static async Task<string?> ErrorAsync(DateTimeOffset? deadline, ISystemConfigProvider config, CancellationToken ct)
    {
        if (deadline is not { } value)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        if (value <= now)
        {
            return PastMessage;
        }

        // So theo ngày giờ Việt Nam: thẻ của trợ lý đặt hạn đúng ngày trần (600 tháng) và app gửi cuối ngày đó.
        var maxYears = (await config.GetAsync(ct)).Document.SavingGoals.MaxDeadlineYears;
        return VietnamTime.DateOf(value) > VietnamTime.DateOf(now).AddYears(maxYears) ? $"Hạn hoàn thành tối đa {maxYears} năm kể từ hôm nay." : null;
    }

    /// <summary>Cùng một thời điểm (app gửi lại hạn cũ khi chỉ đổi tên); lệch dưới một giây là do làm tròn khi đi qua JSON hay DB.</summary>
    public static bool Unchanged(DateTimeOffset? requested, DateTimeOffset? stored)
        => requested is null ? stored is null : stored is { } s && Math.Abs((requested.Value - s).TotalSeconds) < 1;
}
