using FinMate.Application.DataRequests;
using Hangfire;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>Phase 98 (D14): mỗi giờ (phút 10) gửi email sắp hạn / quá hạn của yêu cầu dữ liệu cá nhân.</summary>
public class DataRequestDeadlineJob(DataRequestDeadlineNotifier notifier, TimeProvider clock)
{
    /// <summary>Hai lượt không chạy chồng nhau (khoá theo dòng vẫn giữ an toàn nếu có).</summary>
    [DisableConcurrentExecution(timeoutInSeconds: 0)]
    public Task RunAsync(CancellationToken ct = default) => notifier.RunAsync(clock.GetUtcNow(), ct);
}
