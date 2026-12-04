using FinMate.Application.Ops;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>Chạy vài chục phút một lần: báo các đề xuất việc nhạy cảm đã hết hạn mà chưa ai duyệt.</summary>
public class OpsApprovalExpiryJob(IOpsApprovalExpiryNotifier notifier, ILogger<OpsApprovalExpiryJob> logger)
{
    public async Task RunAsync(CancellationToken ct)
    {
        var sent = await notifier.NotifyAsync(DateTimeOffset.UtcNow, ct);
        if (sent > 0)
        {
            logger.LogInformation("Báo đề xuất hết hạn: {Count} đề xuất", sent);
        }
    }
}
