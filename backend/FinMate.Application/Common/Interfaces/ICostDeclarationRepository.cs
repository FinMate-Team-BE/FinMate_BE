using FinMate.Domain.Entities;

namespace FinMate.Application.Common.Interfaces;

public interface ICostDeclarationRepository
{
    Task<UserCostDeclaration?> GetAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Thay toàn bộ dòng của người dùng (tạo mới nếu chưa có).</summary>
    Task SaveAsync(UserCostDeclaration declaration, CancellationToken ct = default);
}
