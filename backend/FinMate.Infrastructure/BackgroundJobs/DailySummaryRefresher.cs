using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>
/// Chốt lại những ngày ĐÃ chốt mà một thao tác hoàn/đảo vừa đổi số (Phase 81, D7). Hôm nay và tương lai chưa được chốt nên bỏ qua: báo cáo tháng
/// đọc phần đó trực tiếp. Nuốt lỗi: tóm tắt là bản đệm, không được làm hỏng thao tác tiền đã lưu xong.
/// </summary>
public sealed class DailySummaryRefresher : IDailySummaryRefresher
{
    private readonly DailySummaryJob _job;
    private readonly ILogger<DailySummaryRefresher> _logger;
    private readonly Persistence.FinMateDbContext? _context;

    public DailySummaryRefresher(DailySummaryJob job, ILogger<DailySummaryRefresher> logger, Persistence.FinMateDbContext? context = null)
    {
        _job = job;
        _logger = logger;
        _context = context;
    }

    public Task RefreshAsync(Guid userId, IReadOnlyCollection<DateOnly> dates, CancellationToken ct = default)
    {
        var today = VietnamTime.Today();
        var past = dates.Where(d => d < today).Distinct().ToList();
        if (past.Count == 0)
        {
            return Task.CompletedTask;
        }

        // Ultrareview PR #55 (F4): trong transaction khoá dòng thì hoãn tới SAU commit. Một lệnh lỗi trong transaction làm hỏng cả transaction (25P02)
        // và rollback thao tác tiền; sau commit thì lỗi chỉ được ghi lại.
        if (_context?.AfterCommit.IsArmed == true)
        {
            _context.AfterCommit.Enqueue(token => RefreshNowAsync(userId, past, token));
            return Task.CompletedTask;
        }

        return RefreshNowAsync(userId, past, ct);
    }

    private async Task RefreshNowAsync(Guid userId, IReadOnlyList<DateOnly> past, CancellationToken ct)
    {
        foreach (var date in past)
        {
            try
            {
                await _job.SummariseUserAsync(userId, date, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogWarning("Daily summary refresh failed after a transaction change: {ExceptionType}", ex.GetType().Name);
            }
        }
    }
}
