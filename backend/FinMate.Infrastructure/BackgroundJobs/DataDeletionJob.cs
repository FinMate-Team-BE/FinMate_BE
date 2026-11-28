using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>
/// Xoá cứng người dùng đã tới lịch xoá (<c>scheduled_hard_delete_at</c>, Phase 98: hạn hoàn thành theo cấu hình trừ số ngày dự phòng).
/// Đây là trường hợp xoá cứng duy nhất AGENTS.md §3.3 cho phép.
/// Mỗi người được xử lý trong <b>scope DI riêng</b> (DbContext riêng): một lượt lỗi để lại thay đổi trong change tracker của nó (ví dụ event "completed"
/// của một transaction đã rollback) thì thay đổi đó chết theo scope, không lọt vào lần lưu của người sau (review PR #43).
/// </summary>
public class DataDeletionJob
{
    private readonly IServiceScopeFactory _scopes;
    private readonly ILogger<DataDeletionJob>? _logger;
    private readonly TimeProvider _clock;

    public DataDeletionJob(IServiceScopeFactory scopes, ILogger<DataDeletionJob>? logger = null, TimeProvider? clock = null)
    {
        _scopes = scopes;
        _logger = logger;
        _clock = clock ?? TimeProvider.System;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        List<DataDeletionRequest> due;
        using (var listScope = _scopes.CreateScope())
        {
            due = await listScope.ServiceProvider.GetRequiredService<IDataDeletionRequestRepository>().GetDueAsync(_clock.GetUtcNow(), ct);
        }

        foreach (var request in due)
        {
            // Lỗi của một người không được chặn yêu cầu xóa của những người sau: yêu cầu này vẫn chưa xử lý nên đêm sau job thử lại.
            try
            {
                using var scope = _scopes.CreateScope();
                await ProcessAsync(scope.ServiceProvider, request, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger?.LogError("Hard delete failed for deletion request {RequestId}: {ExceptionType}", request.Id, ex.GetType().Name);
            }
        }
    }

    private async Task ProcessAsync(IServiceProvider services, DataDeletionRequest request, CancellationToken ct)
    {
        var deletions = services.GetRequiredService<IDataDeletionRequestRepository>();

        // Phase 98: danh sách được đọc từ đầu lượt; yêu cầu có thể đã bị huỷ khi tới lượt người này. Đọc lại trước khi xoá gì ở ai-service.
        // Khe hở còn lại: huỷ đúng lúc đang gọi ai-service thì dữ liệu ở ai-service vẫn mất, còn người dùng được giữ (ProcessDeletionAsync kiểm lại pending).
        if (!await deletions.IsPendingAsync(request.Id, ct))
        {
            return;
        }

        // Mẫu huấn luyện ở ai-service chỉ tìm được qua người dùng này: xóa TRƯỚC khi xóa tài khoản.
        // Chưa xóa được thì giữ nguyên người dùng và yêu cầu: đêm sau job chạy lại (xóa cứng xong là không còn cách tìm dữ liệu của họ)
        if (services.GetService<ITrainingSampleService>() is { } training && !await training.EraseAsync(request.UserId, ct))
        {
            return;
        }

        // Bộ nhớ món cá nhân ở ai-service cũng chỉ tìm được qua băm của người dùng này: không xóa được thì giữ nguyên người dùng và yêu cầu, đêm sau job thử lại.
        // (Rút đồng ý huấn luyện KHÔNG xóa bộ nhớ này: đó là dữ liệu cá nhân của chính họ, chỉ xóa khi xóa tài khoản.)
        if (services.GetService<IItemMemoryService>() is { } itemMemory && !await itemMemory.EraseAsync(request.UserId, ct))
        {
            return;
        }

        // D7: đánh dấu đã xử lý và đóng dòng sổ nằm trong cùng transaction với việc xoá.
        if (!await services.GetRequiredService<IUserHardDeleter>().ProcessDeletionAsync(request, _clock.GetUtcNow(), ct))
        {
            return;
        }

        if (services.GetService<IAuditLogService>() is { } audit)
        {
            await audit.LogAsync(AuditEvents.DataDeletionProcessed, request.UserId, metadata: new { requestId = request.Id }, ct: ct);
        }
    }
}
