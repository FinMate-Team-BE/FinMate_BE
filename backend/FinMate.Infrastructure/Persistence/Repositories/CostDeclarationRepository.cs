using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Infrastructure.Persistence.Repositories;

public class CostDeclarationRepository : ICostDeclarationRepository
{
    private readonly FinMateDbContext _context;

    public CostDeclarationRepository(FinMateDbContext context)
    {
        _context = context;
    }

    public Task<UserCostDeclaration?> GetAsync(Guid userId, CancellationToken ct = default)
        => _context.UserCostDeclarations.AsNoTracking().FirstOrDefaultAsync(d => d.UserId == userId, ct);

    public async Task SaveAsync(UserCostDeclaration declaration, CancellationToken ct = default)
    {
        var existing = await _context.UserCostDeclarations.FirstOrDefaultAsync(d => d.UserId == declaration.UserId, ct);
        if (existing is null)
        {
            _context.UserCostDeclarations.Add(declaration);
        }
        else
        {
            _context.Entry(existing).CurrentValues.SetValues(declaration);
        }

        await _context.SaveChangesAsync(ct);
    }
}
