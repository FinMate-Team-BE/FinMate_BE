using Microsoft.Extensions.Logging;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Transactions;
using FinMate.Application.Categories.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions.Duplicates;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Infrastructure.BackgroundJobs;

/// <summary>
/// Retries notification_logs stuck in Failed (AI Service was unavailable) up to 3 times.
/// </summary>
public class RetryFailedNotificationJob
{
    private const int MaxRetryCount = 3;

    /// <summary>Request phân tích chờ AI tối đa 35 giây; một log còn Pending sau ngần này là của tiến trình đã chết (review 2026-12-01, G9).</summary>
    private static readonly TimeSpan AbandonedAfter = TimeSpan.FromMinutes(10);

    private readonly INotificationLogRepository _notificationLogRepository;
    private readonly ICategoryRepository _categoryRepository;
    private readonly ITransactionRepository _transactionRepository;
    private readonly IAIServiceClient _aiServiceClient;
    private readonly IDuplicateDetector? _duplicates;  // null: không so trùng (test cũ)
    private readonly Persistence.FinMateDbContext? _context;   // null (test unit): không dọn change tracker sau một log lỗi
    private readonly Microsoft.Extensions.Logging.ILogger<RetryFailedNotificationJob>? _logger;
    private readonly ISystemConfigProvider? _config;   // null (test unit): cửa sổ mặc định

    public RetryFailedNotificationJob(
        INotificationLogRepository notificationLogRepository,
        ICategoryRepository categoryRepository,
        ITransactionRepository transactionRepository,
        IAIServiceClient aiServiceClient,
        IDuplicateDetector? duplicates = null,
        Persistence.FinMateDbContext? context = null,
        Microsoft.Extensions.Logging.ILogger<RetryFailedNotificationJob>? logger = null,
        ISystemConfigProvider? config = null)
    {
        _config = config;
        _duplicates = duplicates;
        _context = context;
        _logger = logger;
        _notificationLogRepository = notificationLogRepository;
        _categoryRepository = categoryRepository;
        _transactionRepository = transactionRepository;
        _aiServiceClient = aiServiceClient;
    }

    public async Task RunAsync(CancellationToken ct = default)
    {
        // F5: chỉ nhận log bỏ dở trong cửa sổ notifications.retryMaxAgeHours; cũ hơn thì đóng lại mà không phân tích.
        var maxAgeHours = _config is null ? new NotificationSettings().RetryMaxAgeHours : (await _config.GetAsync(ct)).Document.Notifications.RetryMaxAgeHours;
        var now = DateTimeOffset.UtcNow;
        await _notificationLogRepository.MarkAbandonedPendingAsFailedAsync(now - AbandonedAfter, now.AddHours(-maxAgeHours), MaxRetryCount, ct);
        var failed = await _notificationLogRepository.GetFailedForRetryAsync(MaxRetryCount, ct);

        foreach (var log in failed)
        {
            // Greptile PR #55: mỗi log một try riêng. Một log hỏng (lỗi bất ngờ) được ghi lại và job đi tiếp; trước đây exception thoát vòng lặp và
            // chặn mọi log sau nó ở mọi lần chạy.
            try
            {
                await RetryOneAsync(log, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger?.LogWarning("Retrying notification log {LogId} failed: {ExceptionType}", log.Id, ex.GetType().Name);
                await MarkFailedQuietlyAsync(log, ex, ct);
            }
        }
    }

    private async Task MarkFailedQuietlyAsync(NotificationLog log, Exception ex, CancellationToken ct)
    {
        try
        {
            _context?.ChangeTracker.Clear();   // bỏ các thay đổi dở của log hỏng, kẻo lượt lưu của log sau mang chúng theo
            log.Status = NotificationLogStatus.Failed;
            log.ErrorMessage = ex.GetType().Name;   // không lưu Exception.Message: có thể chứa nội dung thông báo
            await _notificationLogRepository.UpdateAsync(log, ct);
        }
        catch (Exception inner) when (inner is not OperationCanceledException)
        {
            _logger?.LogWarning("Could not record the failure of notification log {LogId}: {ExceptionType}", log.Id, inner.GetType().Name);
            _context?.ChangeTracker.Clear();
        }
    }

    private async Task RetryOneAsync(NotificationLog log, CancellationToken ct)
    {
        {
            // Tiến trình cũ có thể đã chết SAU khi tạo nháp: chỉ đóng log, không tạo nháp thứ hai. Tính cả nháp đã bị xoá mềm (Greptile PR #55).
            if (await _transactionRepository.AnyForNotificationLogAsync(log.UserId, log.Id, ct))
            {
                log.Status = NotificationLogStatus.Processed;
                log.ProcessedAt = DateTimeOffset.UtcNow;
                log.ErrorMessage = null;
                await _notificationLogRepository.UpdateAsync(log, ct);
                return;
            }

            log.RetryCount++;

            try
            {
                var response = await _aiServiceClient.AnalyzeAsync(
                    new AnalyzeRequest(log.Id, log.UserId, log.PackageName, log.NotificationTitle, log.NotificationBody ?? string.Empty, log.ReceivedAt),
                    ct);

                var pipelineResult = ParsePipelineResult(response.PipelineResult);
                var aiResult = new AiResult
                {
                    NotificationLogId = log.Id,
                    PipelineResult = pipelineResult,
                    ClassifierLabel = response.Classifier.Label,
                    ClassifierConfidence = response.Classifier.Confidence,
                    AmountCents = response.Extraction?.AmountCents,
                    TransactionType = ParseTransactionType(response.Extraction?.TransactionType),
                    MerchantName = response.Extraction?.MerchantName,
                    Description = response.Extraction?.Description,
                    TransactedAt = response.Extraction?.TransactedAt,
                    BalanceAfterCents = response.Extraction?.BalanceAfterCents,
                    ExtractionConfidence = response.Extraction?.Confidence,
                    CategorySlug = response.Categorization?.CategorySlug,
                    CategorizationConfidence = response.Categorization?.Confidence,
                    IsPotentialDuplicate = response.Duplicate?.IsPotentialDuplicate ?? false,
                    DuplicateRequestId = response.Duplicate?.DuplicateRequestId,
                    ClassifierVersion = response.ModelVersions?.Classifier,
                    ExtractorVersion = response.ModelVersions?.Extractor,
                    CategorizerVersion = response.ModelVersions?.Categorizer,
                    ProcessingMs = response.ProcessingMs,
                    CreatedAt = DateTimeOffset.UtcNow,
                };
                // Phase 81/83: như đường chính; job không gửi push, nháp dựng gợi ý khi app đọc nó.
                (aiResult.RelationHint, aiResult.TransferKind, aiResult.DebtHintStrength) = Application.Notifications.NotificationHints.Parse(response.Extraction, aiResult.TransactionType);
                await _notificationLogRepository.DeleteAiResultAsync(log.Id, ct);   // kết quả của tiến trình đã chết (G9)
                await _notificationLogRepository.AddAiResultAsync(aiResult, ct);

                // Phase 82: như đường chính, cờ trùng của AI không còn làm mất thông báo; job không gửi push, nháp nghi trùng chờ trong tab Chờ duyệt.
                var duplicateOf = pipelineResult == PipelineResult.Financial
                    && aiResult.AmountCents is > 0 and <= FinMate.Application.Common.MoneyLimits.MaxAmountCents   // G3
                    && aiResult.TransactionType is not null
                    && log.FinancialAccountId is not null
                        ? await CreateDraftAsync(log, aiResult, ct)
                        : null;

                log.Status = duplicateOf is null ? NotificationLogStatus.Processed : NotificationLogStatus.Duplicate;
                log.ProcessedAt = DateTimeOffset.UtcNow;
                log.ErrorMessage = null;
            }
            catch (AIServiceUnavailableException ex)
            {
                log.ErrorMessage = ex.Message;
            }

            await _notificationLogRepository.UpdateAsync(log, ct);
        }
    }

    /// <summary>Tạo nháp; trả id giao dịch đã ghi chính sự kiện này khi thông báo là bản gửi lại (BR-DUP-05), khi đó không tạo gì.</summary>
    private async Task<Guid?> CreateDraftAsync(NotificationLog log, AiResult aiResult, CancellationToken ct)
    {
        var category = aiResult.CategorySlug is null
            ? null
            : await _categoryRepository.GetVisibleSystemBySlugAsync(log.UserId, aiResult.CategorySlug, ct);

        var now = DateTimeOffset.UtcNow;
        var transaction = new Transaction
        {
            Id = Guid.NewGuid(),
            UserId = log.UserId,
            FinancialAccountId = log.FinancialAccountId!.Value,
            CategoryId = category?.Id,
            AmountCents = aiResult.AmountCents!.Value,
            TransactionType = aiResult.TransactionType!.Value,
            Source = TransactionSource.Notification,
            Status = TransactionStatus.Draft,
            MerchantName = aiResult.MerchantName,
            Description = aiResult.Description,
            TransactedAt = aiResult.TransactedAt ?? log.ReceivedAt,
            BalanceAfterCents = aiResult.BalanceAfterCents,
            CreatedAt = now,
            UpdatedAt = now,
        };
        BankEvent.Stamp(transaction, log, transaction.TransactedAt);

        if (_duplicates is not null
            && (await _duplicates.MarkSuspectedAsync(transaction, log.PackageName, aiResult.DuplicateRequestId, ct)).SameEventId is { } sameEvent)
        {
            return sameEvent;
        }

        await _transactionRepository.AddAsync(transaction, ct);
        return null;
    }

    private static PipelineResult ParsePipelineResult(string value) => value switch
    {
        "financial" => PipelineResult.Financial,
        "non_financial" => PipelineResult.NonFinancial,
        "uncertain" => PipelineResult.Uncertain,
        "extraction_failed" => PipelineResult.ExtractionFailed,
        _ => PipelineResult.Error,
    };

    private static TransactionType? ParseTransactionType(string? value) => value?.ToLowerInvariant() switch
    {
        "debit" => TransactionType.Debit,
        "credit" => TransactionType.Credit,
        _ => null,
    };
}
