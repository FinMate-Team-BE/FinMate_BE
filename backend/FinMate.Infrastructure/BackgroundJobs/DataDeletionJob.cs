using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>
/// Xoá cứng người dùng đã tới lịch xoá (<c>scheduled_hard_delete_at</c>, Phase 98: hạn hoàn thành theo cấu hình trừ số ngày dự phòng).
/// Đây là trường hợp xoá cứng duy nhất AGENTS.md §3.3 cho phép.
/// </summary>
public class DataDeletionJob
{
    private readonly IDataDeletionRequestRepository _dataDeletionRequestRepository;
    private readonly IUserHardDeleter _userHardDeleter;
    private readonly ITrainingSampleService? _trainingSamples;
    private readonly ILogger<DataDeletionJob>? _logger;
    private readonly IItemMemoryService? _itemMemory;  // null: không có dịch vụ bộ nhớ món (test cũ) thì bỏ qua
    private readonly IAuditLogService? _audit;
    private readonly TimeProvider _clock;

    public DataDeletionJob(
        IDataDeletionRequestRepository dataDeletionRequestRepository,
        IUserHardDeleter userHardDeleter,
        ITrainingSampleService? trainingSamples = null,
        ILogger<DataDeletionJob>? logger = null,
        IItemMemoryService? itemMemory = null,
        IAuditLogService? audit = null,
        TimeProvider? clock = null)
    {
        _audit = audit;
        _clock = clock ?? TimeProvider.System;
        _itemMemory = itemMemory;
        _dataDeletionRequestRepository = dataDeletionRequestRepository;
        _userHardDeleter = userHardDeleter;
        _trainingSamples = trainingSamples;
        _logger = logger;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        var due = await _dataDeletionRequestRepository.GetDueAsync(_clock.GetUtcNow(), ct);

        foreach (var request in due)
        {
            // Lỗi của một người không được chặn yêu cầu xóa của những người sau: yêu cầu này vẫn chưa xử lý nên đêm sau job thử lại.
            try
            {
                await ProcessAsync(request, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger?.LogError("Hard delete failed for deletion request {RequestId}: {ExceptionType}", request.Id, ex.GetType().Name);
            }
        }
    }

    private async Task ProcessAsync(DataDeletionRequest request, CancellationToken ct)
    {
        // Phase 98: danh sách được đọc từ đầu lượt; yêu cầu có thể đã bị huỷ khi tới lượt người này. Đọc lại trước khi xoá gì ở ai-service.
        // Khe hở còn lại: huỷ đúng lúc đang gọi ai-service thì dữ liệu ở ai-service vẫn mất, còn người dùng được giữ (ProcessDeletionAsync kiểm lại pending).
        if (!await _dataDeletionRequestRepository.IsPendingAsync(request.Id, ct))
        {
            return;
        }

        // Mẫu huấn luyện ở ai-service chỉ tìm được qua người dùng này: xóa TRƯỚC khi xóa tài khoản.
        // Chưa xóa được thì giữ nguyên người dùng và yêu cầu: đêm sau job chạy lại (xóa cứng xong là không còn cách tìm dữ liệu của họ)
        if (_trainingSamples is not null && !await _trainingSamples.EraseAsync(request.UserId, ct))
        {
            return;
        }

        // Bộ nhớ món cá nhân ở ai-service cũng chỉ tìm được qua băm của người dùng này: không xóa được thì giữ nguyên người dùng và yêu cầu, đêm sau job thử lại.
        // (Rút đồng ý huấn luyện KHÔNG xóa bộ nhớ này: đó là dữ liệu cá nhân của chính họ, chỉ xóa khi xóa tài khoản.)
        if (_itemMemory is not null && !await _itemMemory.EraseAsync(request.UserId, ct))
        {
            return;
        }

        // D7: đánh dấu đã xử lý và đóng dòng sổ nằm trong cùng transaction với việc xoá.
        if (!await _userHardDeleter.ProcessDeletionAsync(request, _clock.GetUtcNow(), ct))
        {
            return;
        }

        if (_audit is not null)
        {
            await _audit.LogAsync(AuditEvents.DataDeletionProcessed, request.UserId, metadata: new { requestId = request.Id }, ct: ct);
        }
    }
}
