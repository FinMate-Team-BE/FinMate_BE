using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Infrastructure.Persistence.Repositories;

public class RefreshTokenRepository : IRefreshTokenRepository
{
    private readonly FinMateDbContext _context;

    public RefreshTokenRepository(FinMateDbContext context)
    {
        _context = context;
    }

    public Task<RefreshToken?> GetByTokenHashAsync(string tokenHash, CancellationToken ct = default)
        => _context.RefreshTokens.FirstOrDefaultAsync(r => r.TokenHash == tokenHash, ct);

    public async Task AddAsync(RefreshToken token, CancellationToken ct = default)
    {
        _context.RefreshTokens.Add(token);
        await _context.SaveChangesAsync(ct);
    }

    public Task RevokeAsync(RefreshToken token, string? replacedByTokenHash = null, CancellationToken ct = default)
    {
        token.RevokedAt = DateTimeOffset.UtcNow;
        token.ReplacedByTokenHash = replacedByTokenHash;
        return Task.CompletedTask;
    }

    public async Task RevokeAllForUserAsync(Guid userId, CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow;
        await _context.RefreshTokens
            .Where(r => r.UserId == userId && r.RevokedAt == null)
            .ExecuteUpdateAsync(setters => setters.SetProperty(r => r.RevokedAt, now), ct);
    }

    public Task SaveChangesAsync(CancellationToken ct = default) => _context.SaveChangesAsync(ct);

    public async Task MarkOpsVerifiedAsync(RefreshToken token, DateTimeOffset verifiedAt, CancellationToken ct = default)
    {
        token.OpsVerifiedAt = verifiedAt;
        await _context.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Review PR #48 (G2): đánh dấu token cũ bằng một UPDATE có điều kiện <c>revoked_at IS NULL</c>, nên trong nhiều lượt refresh cùng token chỉ
    /// một lượt đổi được dòng; các lượt khác nhận false (0 dòng) và không chèn gì. Token mới chèn trong cùng transaction.
    /// </summary>
    public async Task<bool> RotateAsync(RefreshToken oldToken, RefreshToken newToken, CancellationToken ct = default)
    {
        await using var transaction = await _context.Database.BeginTransactionAsync(ct);
        try
        {
            var now = DateTimeOffset.UtcNow;
            var claimed = await _context.RefreshTokens
                .Where(r => r.Id == oldToken.Id && r.RevokedAt == null)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(r => r.RevokedAt, now)
                    .SetProperty(r => r.ReplacedByTokenHash, newToken.TokenHash), ct);
            if (claimed == 0)
            {
                await transaction.RollbackAsync(ct);
                return false;
            }

            _context.RefreshTokens.Add(newToken);
            await _context.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);

            // Đồng bộ thực thể đang được theo dõi với dòng vừa cập nhật thẳng dưới DB.
            oldToken.RevokedAt = now;
            oldToken.ReplacedByTokenHash = newToken.TokenHash;
            return true;
        }
        catch
        {
            await transaction.RollbackAsync(ct);
            throw;
        }
    }
}
