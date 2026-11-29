using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace FinMate.Application.Admin.Commands;

/// <summary>
/// Duyệt, từ chối và gỡ tài liệu tri thức mà không để <c>knowledge_reviews</c> lệch AI Service (Greptile, review lại #39 và PR #45). AI Service và backend là
/// hai DB, không có giao dịch chung; nên backend ghi Ý ĐỊNH (<see cref="KnowledgeReview.PendingStatus"/> + người, thời điểm, ghi chú) trước khi gọi AI Service,
/// rồi hoàn tất: trạng thái và dòng audit trong MỘT giao dịch DB. Hỏng ở bất kỳ đâu sau khi AI Service đã làm thì ý định còn lại; sau
/// <see cref="StaleIntentAfter"/>, lượt kế tiếp trên tài liệu đó (duyệt, từ chối, gỡ) hoặc trang danh sách đối chiếu với AI Service và hoàn tất (audit với người
/// của ý định, kèm <c>CompletedBy = system_reconcile</c>), hoặc coi ý định là bỏ dở nếu AI Service vẫn Draft. Ý định còn mới thì mọi lượt khác nhận 409.
/// </summary>
public sealed partial class AdminKnowledgeService
{
    private const string ReconcileActor = "system_reconcile";
    private const int StaleIntentFactor = 4;
    private static readonly TimeSpan MinimumStaleIntent = TimeSpan.FromMinutes(2);
    private static readonly AiRulesClientOptions DefaultClientOptions = new();

    private enum ReconcileOutcome
    {
        /// <summary>AI Service vẫn Draft: lượt trước không tới nơi, ý định bị thay.</summary>
        Abandoned,

        /// <summary>AI Service đã làm đúng ý định: backend vừa hoàn tất (kèm audit).</summary>
        Completed,

        /// <summary>AI Service ở trạng thái khác ý định (đổi qua đường khác): backend theo AI Service và bỏ ý định.</summary>
        Diverged,
    }

    /// <summary>
    /// S2: ý định chờ AI Service được coi là bỏ dở sau khoảng này — gấp <see cref="StaleIntentFactor"/> lần thời gian tối đa một lần gọi (timeout × số lần thử),
    /// không dưới 2 phút. Tính từ cùng cấu hình mà Program.cs dùng để đặt timeout của client, nên một lượt gọi còn sống không bao giờ bị coi là cũ.
    /// </summary>
    public static TimeSpan StaleIntentAfter(AiRulesClientOptions options)
    {
        var scaled = options.WorstCaseCall * StaleIntentFactor;
        return scaled > MinimumStaleIntent ? scaled : MinimumStaleIntent;
    }

    private bool IsStale(KnowledgeReview review)
        => review.PendingAt is not { } at || DateTimeOffset.UtcNow - at >= StaleIntentAfter(clientOptions ?? DefaultClientOptions);

    private static ConflictException DecisionInProgress()
        => new(KnowledgeErrorCodes.DecisionInProgress, "Tài liệu này đang được người khác xử lý. Thử lại sau ít phút.");

    private static ConflictException AlreadyDecided()
        => new(KnowledgeErrorCodes.NotDraft, "Tài liệu này đã được xử lý. Tải lại để xem trạng thái mới nhất.");

    private static string ActionFor(KnowledgeReviewStatus decision) => decision switch
    {
        KnowledgeReviewStatus.Approved => AiKnowledgeValues.Approve,
        KnowledgeReviewStatus.Rejected => AiKnowledgeValues.Reject,
        _ => AiKnowledgeValues.Retire,
    };

    /// <summary>Trạng thái ở AI Service khi ý định đã có hiệu lực: từ chối và gỡ đều để tài liệu ở Retired.</summary>
    private static string AiStatusFor(KnowledgeReviewStatus decision)
        => decision == KnowledgeReviewStatus.Approved ? AiKnowledgeValues.Approved : AiKnowledgeValues.Retired;

    private static string AuditEventFor(KnowledgeReviewStatus decision) => decision switch
    {
        KnowledgeReviewStatus.Approved => AuditEvents.AdminKnowledgeApproved,
        KnowledgeReviewStatus.Rejected => AuditEvents.AdminKnowledgeRejected,
        _ => AuditEvents.AdminKnowledgeRetired,
    };

    /// <summary>Một lượt duyệt / từ chối / gỡ: xử lý ý định cũ → ghi ý định → gọi AI Service → hoàn tất.</summary>
    private async Task<JsonElement?> DecideAsync(Guid adminId, Guid documentId, KnowledgeReviewStatus decision, string? note, string? ip, CancellationToken ct)
    {
        var review = await LoadDecidableAsync(adminId, documentId, decision, ct);
        if (reviews is null)
        {
            return await DecideUntrackedAsync(adminId, documentId, decision, ip, ct);
        }

        var (finished, document) = await SettleEarlierIntentAsync(review, decision, ct);
        if (finished)
        {
            return document; // thử lại đúng quyết định đã có hiệu lực ở AI Service: xong, không gửi lần hai
        }

        review = await RecordIntentAsync(documentId, review, decision, adminId, note, ct);
        var result = await SendDecisionAsync(adminId, review, decision, ct);
        await TryCompleteAsync(review, ip);
        return result;
    }

    /// <summary>Duyệt / từ chối: quyền, không tự quyết, còn là nháp (<see cref="RequireDecidableAsync"/>). Gỡ: chỉ cần quyền; AI Service tự chặn chuyển sai.</summary>
    private async Task<KnowledgeReview?> LoadDecidableAsync(Guid adminId, Guid documentId, KnowledgeReviewStatus decision, CancellationToken ct)
    {
        if (decision != KnowledgeReviewStatus.Retired)
        {
            return await RequireDecidableAsync(adminId, documentId, ct);
        }

        await RequireApproverAsync(adminId, ct);
        return reviews is null ? null : await reviews.GetAsync(documentId, ct);
    }

    private async Task<JsonElement?> DecideUntrackedAsync(Guid adminId, Guid documentId, KnowledgeReviewStatus decision, string? ip, CancellationToken ct)
    {
        var result = await TransitionAsync(adminId, documentId, ActionFor(decision), ct);
        await audit.LogAsync(AuditEventFor(decision), adminId, ip, new { DocumentId = documentId, SubmittedBy = (Guid?)null }, ct);
        return result;
    }

    /// <summary>
    /// Ý định của lượt trước: còn mới → 409; đã cũ → đối chiếu với AI Service. Trả <c>Finished</c> khi lượt trước chính là quyết định này và đã có hiệu lực.
    /// Gỡ thì đi tiếp sau khi lượt trước đã được hoàn tất (và audit); duyệt / từ chối gặp lượt trước đã có hiệu lực khác mình → 409.
    /// </summary>
    private async Task<(bool Finished, JsonElement? Document)> SettleEarlierIntentAsync(KnowledgeReview? review, KnowledgeReviewStatus decision, CancellationToken ct)
    {
        if (review?.PendingStatus is null)
        {
            return (false, null);
        }

        if (!IsStale(review))
        {
            throw DecisionInProgress();
        }

        var (outcome, document) = await ReconcileAsync(review, ct);
        if (outcome == ReconcileOutcome.Completed && review.Status == decision)
        {
            return (true, document);
        }

        if (outcome == ReconcileOutcome.Abandoned || decision == KnowledgeReviewStatus.Retired)
        {
            return (false, null);
        }

        throw AlreadyDecided();
    }

    /// <summary>Ghi ý định trước khi gọi AI Service. Tài liệu chưa có dòng (tài liệu cũ, D16/S3) được thêm một dòng không có người soạn. Hai người cùng ghi → 409.</summary>
    private async Task<KnowledgeReview> RecordIntentAsync(
        Guid documentId, KnowledgeReview? review, KnowledgeReviewStatus decision, Guid adminId, string? note, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var isNew = review is null;
        review ??= new KnowledgeReview { DocumentId = documentId, SubmittedBy = null, SubmittedAt = now, Status = KnowledgeReviewStatus.Draft };
        review.PendingStatus = decision;
        review.PendingBy = adminId;
        review.PendingAt = now;
        review.PendingNote = note;
        if (isNew)
        {
            await reviews!.AddAsync(review, ct);
        }
        else
        {
            await reviews!.SaveChangesAsync(ct);
        }

        return review;
    }

    /// <summary>
    /// AI Service trả lời hẳn là không (404/409/422): bên đó không đổi gì, nên bỏ ý định để người sau không phải chờ. Lỗi mạng / timeout thì GIỮ ý định:
    /// không biết AI Service đã làm chưa, lần sau sẽ đối chiếu.
    /// </summary>
    private async Task<JsonElement?> SendDecisionAsync(Guid adminId, KnowledgeReview review, KnowledgeReviewStatus decision, CancellationToken ct)
    {
        try
        {
            return await TransitionAsync(adminId, review.DocumentId, ActionFor(decision), ct);
        }
        catch (AiRuleException)
        {
            await ClearIntentAsync(review);
            throw;
        }
    }

    /// <summary>Quyết định ĐÃ có hiệu lực ở AI Service: hoàn tất hỏng thì vẫn trả thành công; ý định còn trong DB và được hoàn tất ở lượt sau hoặc ở danh sách.</summary>
    private async Task TryCompleteAsync(KnowledgeReview review, string? ip)
    {
        try
        {
            await CompleteAsync(review, ip, completedBy: null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("Tài liệu tri thức {DocumentId} đã đổi ở AI Service nhưng chưa ghi xong ở backend ({ExceptionType}); sẽ hoàn tất sau", review.DocumentId, ex.GetType().Name);
        }
    }

    /// <summary>
    /// Hoàn tất ý định: trạng thái (và người quyết, nếu là duyệt / từ chối) cùng dòng audit trong MỘT giao dịch; hỏng bất kỳ phần nào thì cả hai bị huỷ và ý định còn.
    /// Không theo <c>ct</c> của request: AI Service đã làm xong, phần ghi này không được bỏ dở.
    /// </summary>
    private Task CompleteAsync(KnowledgeReview review, string? ip, string? completedBy)
        => reviews!.RunInTransactionAsync(async () =>
        {
            var decision = review.PendingStatus!.Value;
            var actor = review.PendingBy!.Value;
            ApplyIntent(review);
            await reviews.SaveChangesAsync(CancellationToken.None);
            object metadata = completedBy is null
                ? new { review.DocumentId, review.SubmittedBy }
                : new { review.DocumentId, review.SubmittedBy, CompletedBy = completedBy };
            await audit.LogAsync(AuditEventFor(decision), actor, ip, metadata, CancellationToken.None);
        }, CancellationToken.None);

    /// <summary>Gỡ không ghi đè người duyệt / từ chối: lịch sử quyết định trên dòng giữ nguyên, việc gỡ nằm ở audit.</summary>
    private static void ApplyIntent(KnowledgeReview review)
    {
        var decision = review.PendingStatus!.Value;
        review.Status = decision;
        if (decision != KnowledgeReviewStatus.Retired)
        {
            review.DecidedBy = review.PendingBy;
            review.DecidedAt = review.PendingAt;
            review.DecisionNote = review.PendingNote;
        }

        ClearIntentFields(review);
    }

    private static void ClearIntentFields(KnowledgeReview review)
    {
        review.PendingStatus = null;
        review.PendingBy = null;
        review.PendingAt = null;
        review.PendingNote = null;
    }

    private async Task ClearIntentAsync(KnowledgeReview review)
    {
        ClearIntentFields(review);
        try
        {
            await reviews!.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("Không bỏ được ý định của tài liệu tri thức {DocumentId} ({ExceptionType}); nó hết hạn sau ngưỡng", review.DocumentId, ex.GetType().Name);
        }
    }

    /// <summary>Đối chiếu một ý định đã cũ với trạng thái ở AI Service; mỗi ý định có đích riêng (<see cref="AiStatusFor"/>).</summary>
    private async Task<(ReconcileOutcome Outcome, JsonElement? Document)> ReconcileAsync(KnowledgeReview review, CancellationToken ct)
    {
        var document = await GetDocumentAsync(review.DocumentId, ct);
        var aiStatus = StringOf(document, "status");
        if (aiStatus == AiKnowledgeValues.Draft)
        {
            return (ReconcileOutcome.Abandoned, document);
        }

        if (aiStatus == AiStatusFor(review.PendingStatus!.Value))
        {
            await CompleteAsync(review, null, ReconcileActor);
            return (ReconcileOutcome.Completed, document);
        }

        logger?.LogWarning("Ý định của tài liệu tri thức {DocumentId} không khớp trạng thái ở AI Service; theo AI Service", review.DocumentId);
        review.Status = aiStatus == AiKnowledgeValues.Approved ? KnowledgeReviewStatus.Approved : KnowledgeReviewStatus.Retired;
        ClearIntentFields(review);
        await reviews!.SaveChangesAsync(CancellationToken.None);
        return (ReconcileOutcome.Diverged, document);
    }

    /// <summary>
    /// S3: trang danh sách đã có trạng thái AI Service của từng tài liệu; ý định đã cũ mà AI Service đã làm đúng thì hoàn tất luôn (trạng thái + audit cùng giao dịch).
    /// Ý định còn mới thì bỏ qua (lượt đó có thể vẫn đang chạy). Cố gắng tối đa: lỗi chỉ ghi cảnh báo, không làm hỏng danh sách.
    /// </summary>
    private async Task<KnowledgeReview?> TryFinishFromListAsync(KnowledgeReview listed, string? aiStatus)
    {
        if (!IsStale(listed) || aiStatus != AiStatusFor(listed.PendingStatus!.Value))
        {
            return null;
        }

        try
        {
            var tracked = await reviews!.GetAsync(listed.DocumentId, CancellationToken.None);
            if (tracked?.PendingStatus != listed.PendingStatus || !IsStale(tracked))
            {
                return tracked;
            }

            await CompleteAsync(tracked, null, ReconcileActor);
            return tracked;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("Không hoàn tất được ý định của tài liệu tri thức {DocumentId} từ danh sách ({ExceptionType})", listed.DocumentId, ex.GetType().Name);
            return null;
        }
    }
}
