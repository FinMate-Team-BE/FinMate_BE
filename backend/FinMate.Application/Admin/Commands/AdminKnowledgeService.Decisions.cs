using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using Microsoft.Extensions.Logging;

namespace FinMate.Application.Admin.Commands;

/// <summary>
/// Duyệt / từ chối tài liệu tri thức mà không để <c>knowledge_reviews</c> dở dang (Greptile, review lại #39). AI Service và backend là hai DB, nên không có một giao
/// dịch chung; thay vào đó backend ghi Ý ĐỊNH (<see cref="KnowledgeReview.PendingStatus"/> + người quyết + ghi chú) TRƯỚC khi gọi AI Service, rồi mới hoàn tất.
/// Hỏng ở giữa thì ý định còn lại: sau <see cref="StaleIntentAfter"/>, lượt thử lại hoặc trang danh sách đối chiếu với trạng thái ở AI Service và hoàn tất
/// (audit như đường thường, người quyết là người của ý định, kèm <c>CompletedBy = system_reconcile</c>), hoặc coi ý định là bỏ dở nếu AI Service vẫn Draft.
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

        /// <summary>AI Service đã làm đúng ý định: backend vừa hoàn tất.</summary>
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
        => review.DecidedAt is not { } at || DateTimeOffset.UtcNow - at >= StaleIntentAfter(clientOptions ?? DefaultClientOptions);

    private static ConflictException DecisionInProgress()
        => new(KnowledgeErrorCodes.DecisionInProgress, "Tài liệu này đang được người khác duyệt hoặc từ chối. Thử lại sau ít phút.");

    private static string ActionFor(KnowledgeReviewStatus decision) => decision == KnowledgeReviewStatus.Approved ? "approve" : "reject";

    private static string AiStatusFor(KnowledgeReviewStatus decision) => decision == KnowledgeReviewStatus.Approved ? "Approved" : "Retired";

    private static string AuditEventFor(KnowledgeReviewStatus decision)
        => decision == KnowledgeReviewStatus.Approved ? AuditEvents.AdminKnowledgeApproved : AuditEvents.AdminKnowledgeRejected;

    private AiRulesRequest Transition(Guid adminId, Guid documentId, KnowledgeReviewStatus decision)
        => new(HttpMethod.Post, $"documents/{documentId}/{ActionFor(decision)}", null, null, adminId, Area);

    private async Task<JsonElement?> DecideAsync(Guid adminId, Guid documentId, KnowledgeReviewStatus decision, string? note, string? ip, CancellationToken ct)
    {
        var review = await RequireDecidableAsync(adminId, documentId, ct);
        if (reviews is null)
        {
            var direct = await client.SendAsync(Transition(adminId, documentId, decision), ct);
            await audit.LogAsync(AuditEventFor(decision), adminId, ip, new { DocumentId = documentId, SubmittedBy = (Guid?)null }, ct);
            return direct;
        }

        if (review?.PendingStatus is not null)
        {
            if (!IsStale(review))
            {
                throw DecisionInProgress();
            }

            var (outcome, document) = await ReconcileAsync(review, ct);
            if (outcome == ReconcileOutcome.Completed && review.Status == decision)
            {
                return document; // thử lại đúng quyết định đã có hiệu lực ở AI Service: xong, không gửi lần hai
            }

            if (outcome != ReconcileOutcome.Abandoned)
            {
                throw new ConflictException(KnowledgeErrorCodes.NotDraft, "Tài liệu này đã được xử lý. Tải lại để xem trạng thái mới nhất.");
            }
        }

        review = await RecordIntentAsync(documentId, review, decision, adminId, note, ct);
        JsonElement? result;
        try
        {
            result = await client.SendAsync(Transition(adminId, documentId, decision), ct);
        }
        catch (AiRuleException)
        {
            // AI Service trả lời hẳn là không (404/409/422): bên đó không đổi gì, nên bỏ ý định để người sau không phải chờ. Lỗi mạng / timeout thì GIỮ ý định:
            // không biết AI Service đã làm chưa, lần sau sẽ đối chiếu.
            await ClearIntentAsync(review);
            throw;
        }

        try
        {
            await CompleteAsync(review, ip, completedBy: null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Quyết định ĐÃ có hiệu lực ở AI Service; ý định còn trong DB và sẽ được hoàn tất khi thử lại hoặc mở danh sách.
            logger?.LogWarning("Tài liệu tri thức {DocumentId} đã đổi ở AI Service nhưng chưa ghi xong ở backend ({ExceptionType}); sẽ hoàn tất sau", documentId, ex.GetType().Name);
        }

        return result;
    }

    /// <summary>Ghi ý định trước khi gọi AI Service. Tài liệu cũ (không có dòng) được thêm một dòng không có người soạn (D16, S3). Hai người cùng ghi → 409.</summary>
    private async Task<KnowledgeReview> RecordIntentAsync(
        Guid documentId, KnowledgeReview? review, KnowledgeReviewStatus decision, Guid adminId, string? note, CancellationToken ct)
    {
        var now = DateTimeOffset.UtcNow;
        var isNew = review is null;
        review ??= new KnowledgeReview { DocumentId = documentId, SubmittedBy = null, SubmittedAt = now, Status = KnowledgeReviewStatus.Draft };
        review.PendingStatus = decision;
        review.DecidedBy = adminId;
        review.DecidedAt = now;
        review.DecisionNote = note;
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

    /// <summary>Hoàn tất ý định: trạng thái thành quyết định, rồi audit. Không theo <c>ct</c> của request: AI Service đã làm xong, phần ghi này không được bỏ dở.</summary>
    private async Task CompleteAsync(KnowledgeReview review, string? ip, string? completedBy)
    {
        var decision = review.PendingStatus!.Value;
        review.Status = decision;
        review.PendingStatus = null;
        await reviews!.SaveChangesAsync(CancellationToken.None);
        object metadata = completedBy is null
            ? new { review.DocumentId, review.SubmittedBy }
            : new { review.DocumentId, review.SubmittedBy, CompletedBy = completedBy };
        await audit.LogAsync(AuditEventFor(decision), review.DecidedBy!.Value, ip, metadata, CancellationToken.None);
    }

    private async Task ClearIntentAsync(KnowledgeReview review)
    {
        review.PendingStatus = null;
        review.DecidedBy = null;
        review.DecidedAt = null;
        review.DecisionNote = null;
        try
        {
            await reviews!.SaveChangesAsync(CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning("Không bỏ được ý định của tài liệu tri thức {DocumentId} ({ExceptionType}); nó hết hạn sau ngưỡng", review.DocumentId, ex.GetType().Name);
        }
    }

    /// <summary>Đối chiếu một ý định đã cũ với trạng thái ở AI Service.</summary>
    private async Task<(ReconcileOutcome Outcome, JsonElement? Document)> ReconcileAsync(KnowledgeReview review, CancellationToken ct)
    {
        var document = await GetDocumentAsync(review.DocumentId, ct);
        var aiStatus = StringOf(document, "status");
        if (aiStatus == "Draft")
        {
            return (ReconcileOutcome.Abandoned, document);
        }

        if (aiStatus == AiStatusFor(review.PendingStatus!.Value))
        {
            await CompleteAsync(review, null, ReconcileActor);
            return (ReconcileOutcome.Completed, document);
        }

        logger?.LogWarning("Ý định của tài liệu tri thức {DocumentId} không khớp trạng thái ở AI Service; theo AI Service", review.DocumentId);
        review.Status = aiStatus == "Approved" ? KnowledgeReviewStatus.Approved : KnowledgeReviewStatus.Retired;
        review.PendingStatus = null;
        await reviews!.SaveChangesAsync(CancellationToken.None);
        return (ReconcileOutcome.Diverged, document);
    }

    /// <summary>
    /// S3: trang danh sách đã có trạng thái AI Service của từng tài liệu; ý định đã cũ mà AI Service đã làm đúng thì hoàn tất luôn. Ý định còn mới thì bỏ qua
    /// (lượt quyết có thể vẫn đang chạy và sẽ tự hoàn tất). Cố gắng tối đa: lỗi chỉ ghi cảnh báo, không làm hỏng danh sách.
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
