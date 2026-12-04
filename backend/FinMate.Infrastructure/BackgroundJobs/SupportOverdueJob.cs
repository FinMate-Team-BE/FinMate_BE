using FinMate.Application.Support;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>Chạy vài phút một lần: báo người phụ trách các ca vừa quá hạn. Việc dọn ca đóng nằm ở <see cref="SupportRetentionJob"/>.</summary>
public class SupportOverdueJob(ISupportOverdueNotifier notifier, ILogger<SupportOverdueJob> logger)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var sent = await notifier.NotifyAsync(DateTimeOffset.UtcNow, ct);
        if (sent > 0)
        {
            logger.LogInformation("Báo ca hỗ trợ trễ hạn: {Count} ca", sent);
        }
    }
}
