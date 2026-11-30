using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace FinMate.Application.Transactions.Commands;

/// <summary>
/// Chặn việc làm lại của chat / voice khi client gửi lại cùng <c>clientRequestId</c> (review SePay G1/G4). Id đã có giao dịch của CHÍNH người gọi thì trả
/// giao dịch đó, không gọi STT hay AI; id của người khác coi như chưa có (repository lọc theo user, ràng buộc unique là <c>(user_id, client_request_id)</c>).
/// Id chưa có giao dịch: một khoá ngắn (<c>SET NX</c>) cho mỗi kênh để các request song song chỉ một cái chạy, cái còn lại nhận 409.
/// </summary>
public sealed class ClientRequestReplay(ITransactionRepository transactions, ICacheService cache, ILogger<ClientRequestReplay>? logger = null)
{
    /// <summary>Đủ cho STT + AI chậm nhất (Refit tới ai-service 35 s); khoá tự hết hạn nếu tiến trình chết giữa chừng.</summary>
    private static readonly TimeSpan LeaseTtl = TimeSpan.FromMinutes(2);
    private readonly ILogger<ClientRequestReplay>? _logger = logger;

    /// <summary>Câu trả lời ghi sẵn cho một lần gửi lại đã có giao dịch.</summary>
    public const string ReplayIntent = "replay";

    public Task<Transaction?> FindSavedAsync(Guid userId, Guid clientRequestId, CancellationToken ct = default)
        => transactions.GetByClientRequestIdAsync(userId, clientRequestId, ct);

    /// <summary>
    /// Trước khi làm việc tốn tiền (STT, AI): đã có giao dịch → trả nó (<c>Saved</c>), không giữ khoá. Chưa có → giữ khoá (<c>Lease</c>), rồi tra lại một lần
    /// nữa khi đã có khoá; nếu request khác đang giữ khoá thì tra lại một lần (có thể nó vừa lưu xong) rồi mới 409.
    /// </summary>
    public async Task<(Transaction? Saved, IAsyncDisposable? Lease)> BeginAsync(string channel, Guid userId, Guid clientRequestId, CancellationToken ct = default)
    {
        if (await FindSavedAsync(userId, clientRequestId, ct) is { } saved)
        {
            return (saved, null);
        }

        IAsyncDisposable lease;
        try
        {
            lease = await EnterAsync(channel, userId, clientRequestId, ct);
        }
        catch (ConflictException)
        {
            var finished = await FindSavedAsync(userId, clientRequestId, ct);
            if (finished is null)
            {
                throw;
            }

            return (finished, null);
        }

        // Từ đây tới lúc trao khoá cho người gọi là chỗ DUY NHẤT khoá có thể bị bỏ rơi: người gọi chỉ vào `await using (lease)` sau khi hàm này trả về.
        // Lỗi bất kỳ ở đây, kể cả huỷ request, thì nhả khoá rồi ném lại lỗi gốc, để lần thử lại không bị 409 tới hết LeaseTtl (Greptile PR #47).
        try
        {
            // Tra lại SAU khi có khoá: request khác có thể đã lưu và nhả khoá giữa lần tra đầu và lúc lấy khoá.
            if (await FindSavedAsync(userId, clientRequestId, ct) is { } savedMeanwhile)
            {
                await ReleaseQuietlyAsync(lease);
                return (savedMeanwhile, null);
            }

            return (null, lease);
        }
        catch
        {
            await ReleaseQuietlyAsync(lease);
            throw;
        }
    }

    /// <summary>Nhả khoá không theo token của request. Nhả hỏng thì chỉ ghi cảnh báo (không kèm khoá): khoá tự hết hạn, còn lỗi gốc của người gọi mới quan trọng.</summary>
    private async Task ReleaseQuietlyAsync(IAsyncDisposable lease)
    {
        try
        {
            await lease.DisposeAsync();
        }
        catch (Exception ex)
        {
            _logger?.LogWarning("Không nhả được khoá chống gửi lại ({ExceptionType}); khoá tự hết hạn sau {Minutes} phút", ex.GetType().Name, LeaseTtl.TotalMinutes);
        }
    }

    /// <summary>Kết quả chat cho một lần gửi lại: đúng giao dịch đã lưu, như lần đầu trả <c>Saved</c>.</summary>
    public static ChatResultDto Replayed(Transaction saved)
        => new(ChatActions.Saved, ReplayIntent, "Giao dịch này đã được ghi trước đó.", TransactionMapper.ToDto(saved), null, null);

    /// <summary>Giữ quyền chạy cho (kênh, người dùng, id). Request khác đang giữ thì 409; nhả bằng <c>DisposeAsync</c>, kể cả khi lỗi.</summary>
    public async Task<IAsyncDisposable> EnterAsync(string channel, Guid userId, Guid clientRequestId, CancellationToken ct = default)
    {
        var key = $"client-request:{channel}:{userId}:{clientRequestId}";
        if (!await cache.SetIfNotExistsAsync(key, "1", LeaseTtl, ct))
        {
            throw new ConflictException(TransactionErrorCodes.RequestInProgress, "Yêu cầu này đang được xử lý. Thử lại sau giây lát.");
        }

        return new Lease(cache, key);
    }

    private sealed class Lease(ICacheService cache, string key) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync() => await cache.RemoveAsync(key, CancellationToken.None);
    }
}
