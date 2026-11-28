using FinMate.Application.DataRequests;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>Phase 98 (D14): mỗi giờ (phút 10) gửi email sắp hạn / quá hạn của yêu cầu dữ liệu cá nhân.</summary>
public class DataRequestDeadlineJob(DataRequestDeadlineNotifier notifier, TimeProvider clock)
{
    public Task RunAsync(CancellationToken ct = default) => notifier.RunAsync(clock.GetUtcNow(), ct);
}
