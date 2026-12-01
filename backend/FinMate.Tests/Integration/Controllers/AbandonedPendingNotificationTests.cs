using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.BackgroundJobs;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, G9: server dừng sau khi lưu log <c>Pending</c> và trước khi có kết quả AI thì giao dịch mất, vì app gửi lại chỉ nhận lại log đó
/// và job thử lại chỉ lấy <c>Failed</c>. Job giờ nhận các log <c>Pending</c> cũ hơn 10 phút (một câu UPDATE, nên không ai nhận trùng) và chạy lại;
/// log nào đã có nháp thì chỉ được đóng lại, không tạo nháp thứ hai.
/// </summary>
[Collection("Integration")]
public class AbandonedPendingNotificationTests : IClassFixture<RefundApiFactory>
{
    private readonly RefundApiFactory _factory;
    private readonly BankBalanceApi _api;

    public AbandonedPendingNotificationTests(RefundApiFactory factory)
    {
        _factory = factory;
        _api = new BankBalanceApi(factory);
    }

    [Fact]
    public async Task AnAbandonedPendingLog_IsRetried_AndAFreshOneIsLeftAlone()
    {
        var w = await _api.StartAsync();
        Scenario(70_000);
        var old = await PendingAsync(w, minutesAgo: 20, withAiResult: true);
        var fresh = await PendingAsync(w, minutesAgo: 1, withAiResult: false);

        await RunJobAsync();

        (await LogAsync(old)).Status.Should().Be(NotificationLogStatus.Processed);
        (await _api.Base.WithDbAsync(db => db.Transactions.CountAsync(t => t.NotificationLogId == old))).Should().Be(1);
        (await LogAsync(fresh)).Status.Should().Be(NotificationLogStatus.Pending, "request đó có thể vẫn đang chạy");
    }

    [Fact]
    public async Task AnAbandonedLogThatAlreadyHasADraft_IsClosed_WithoutASecondDraft()
    {
        var w = await _api.StartAsync();
        Scenario(70_000);
        var old = await PendingAsync(w, minutesAgo: 20, withAiResult: true);
        await _api.Base.WithDbAsync(async db =>
        {
            var log = await db.NotificationLogs.SingleAsync(l => l.Id == old);
            var draft = new Transaction
            {
                Id = Guid.NewGuid(), UserId = w.UserId, FinancialAccountId = w.Vcb, AmountCents = 70_000, TransactionType = TransactionType.Debit,
                Source = TransactionSource.Notification, Status = TransactionStatus.Draft, TransactedAt = log.ReceivedAt,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            };
            FinMate.Application.Transactions.BankEvent.Stamp(draft, log, log.ReceivedAt);
            db.Transactions.Add(draft.WithBankEventKey(db));
            return await db.SaveChangesAsync();
        });

        await RunJobAsync();

        (await LogAsync(old)).Status.Should().Be(NotificationLogStatus.Processed);
        (await _api.Base.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == w.UserId && t.AmountCents == 70_000))).Should().Be(1);
    }

    /// <summary>Greptile PR #55: nháp đã tạo rồi người dùng xoá, trước khi job đóng log. Job phải thấy cả dòng đã xoá mềm, không phân tích lại.</summary>
    [Fact]
    public async Task AnAbandonedLogWhoseDraftWasDeleted_IsClosed_WithoutANewDraft()
    {
        var w = await _api.StartAsync();
        Scenario(70_000);
        var old = await PendingAsync(w, minutesAgo: 20, withAiResult: true);
        var draftId = Guid.NewGuid();
        await _api.Base.WithDbAsync(async db =>
        {
            var log = await db.NotificationLogs.SingleAsync(l => l.Id == old);
            var draft = new Transaction
            {
                Id = draftId, UserId = w.UserId, FinancialAccountId = w.Vcb, AmountCents = 70_000, TransactionType = TransactionType.Debit,
                Source = TransactionSource.Notification, Status = TransactionStatus.Draft, TransactedAt = log.ReceivedAt,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow, DeletedAt = DateTimeOffset.UtcNow,
            };
            FinMate.Application.Transactions.BankEvent.Stamp(draft, log, log.ReceivedAt);
            db.Transactions.Add(draft);
            return await db.SaveChangesAsync();
        });

        await RunJobAsync();

        (await LogAsync(old)).Status.Should().Be(NotificationLogStatus.Processed);
        (await _api.Base.WithDbAsync(db => db.Transactions.IgnoreQueryFilters().CountAsync(t => t.UserId == w.UserId && t.AmountCents == 70_000)))
            .Should().Be(1, "không tạo nháp thứ hai cho cùng một thông báo");
    }

    /// <summary>
    /// Ultrareview PR #55 (F5): chỉ log Pending trong <c>notifications.retryMaxAgeHours</c> (mặc định 48 giờ) mới được phân tích lại. Log cũ hơn (có
    /// thể đã mất nội dung sau 90 ngày) được đóng lại, không gửi AI và không tạo nháp cho một sự kiện đã quá cũ.
    /// </summary>
    [Fact]
    public async Task APendingLogThreeDaysOld_IsClosed_WithoutBeingAnalysed()
    {
        var w = await _api.StartAsync();
        Scenario(70_000);
        var stale = await PendingAsync(w, minutesAgo: 3 * 24 * 60, withAiResult: false);

        await RunJobAsync();
        await RunJobAsync();

        var log = await LogAsync(stale);
        log.Status.Should().Be(NotificationLogStatus.Failed);
        log.ErrorMessage.Should().Be("abandoned_too_old");
        (await _api.Base.WithDbAsync(db => db.Transactions.IgnoreQueryFilters().CountAsync(t => t.NotificationLogId == stale))).Should().Be(0, "kịch bản AI trả về một khoản chi: được phân tích thì đã có nháp");
    }

    private static void Scenario(long amount)
        => FakeAIServiceClient.SetScenario(BankBalanceApi.Vcb, new AnalyzeResponse(
            "financial", new ClassifierResult("financial", 0.97),
            new ExtractionResult(amount, "debit", "Cửa hàng", "Giao dịch", DateTimeOffset.UtcNow.AddMinutes(-30), null, 0.95),
            new CategorizationResult("shopping", 0.95), new DuplicateResult(false, null), new ModelVersions("1", "1", "1"), 10));

    private Task<Guid> PendingAsync(TransferApi.Wallets w, int minutesAgo, bool withAiResult)
        => _api.Base.WithDbAsync(async db =>
        {
            var at = DateTimeOffset.UtcNow.AddMinutes(-minutesAgo);
            var log = new NotificationLog
            {
                Id = Guid.NewGuid(), UserId = w.UserId, FinancialAccountId = w.Vcb, PackageName = BankBalanceApi.Vcb, NotificationTitle = "VCB",
                NotificationBody = $"-70,000 {Guid.NewGuid():N}", ContentHash = Guid.NewGuid().ToString("N"), ReceivedAt = at,
                Status = NotificationLogStatus.Pending, CreatedAt = at,
            };
            db.NotificationLogs.Add(log);
            if (withAiResult)
            {
                // Tiến trình chết SAU khi đã lưu kết quả AI: lượt chạy lại không được vấp unique uq_ai_results_notification_log_id.
                db.AiResults.Add(new AiResult { Id = Guid.NewGuid(), NotificationLogId = log.Id, PipelineResult = PipelineResult.Financial, CreatedAt = at });
            }

            await db.SaveChangesAsync();
            return log.Id;
        });

    private Task<NotificationLog> LogAsync(Guid id) => _api.Base.WithDbAsync(db => db.NotificationLogs.AsNoTracking().SingleAsync(l => l.Id == id));

    private async Task RunJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<RetryFailedNotificationJob>().RunAsync();
    }
}
