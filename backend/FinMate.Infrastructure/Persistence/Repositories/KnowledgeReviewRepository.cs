using FinMate.Application.Admin.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace FinMate.Infrastructure.Persistence.Repositories;

public class KnowledgeReviewRepository(FinMateDbContext context) : IKnowledgeReviewRepository
{
    public Task<KnowledgeReview?> GetAsync(Guid documentId, CancellationToken ct = default)
        => context.KnowledgeReviews.FirstOrDefaultAsync(r => r.DocumentId == documentId, ct);

    public async Task<IReadOnlyDictionary<Guid, KnowledgeReview>> GetManyAsync(IReadOnlyCollection<Guid> documentIds, CancellationToken ct = default)
        => documentIds.Count == 0
            ? new Dictionary<Guid, KnowledgeReview>()
            : await context.KnowledgeReviews.AsNoTracking().Where(r => documentIds.Contains(r.DocumentId)).ToDictionaryAsync(r => r.DocumentId, ct);

    public async Task AddAsync(KnowledgeReview review, CancellationToken ct = default)
    {
        context.KnowledgeReviews.Add(review);
        await SaveChangesAsync(ct);
    }

    /// <summary>Dòng vừa bị lượt khác đổi (xmin) hoặc lượt khác vừa thêm dòng cho cùng tài liệu: 409, không ghi đè.</summary>
    public async Task SaveChangesAsync(CancellationToken ct = default)
    {
        try
        {
            await context.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            context.ChangeTracker.Clear();
            throw new ConflictException(KnowledgeErrorCodes.DecisionInProgress, "Tài liệu này đang được người khác duyệt hoặc từ chối. Thử lại sau ít phút.");
        }
    }

    public async Task RunInTransactionAsync(Func<Task> work, CancellationToken ct = default)
    {
        await using var transaction = await context.Database.BeginTransactionAsync(ct);
        try
        {
            await work();
            await transaction.CommitAsync(ct);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            context.ChangeTracker.Clear(); // các dòng EF tưởng đã lưu (review, audit) không còn trong DB
            throw;
        }
    }

    public async Task<DateTimeOffset?> GetTrackedSinceAsync(CancellationToken ct = default)
        => (await context.KnowledgeReviewCutovers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == 1, ct))?.TrackedSince;
}
