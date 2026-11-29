using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FluentValidation;
using FluentValidation.Results;

namespace FinMate.Application.SafeSpend;

/// <summary>Bốn nhóm khoản trừ phải được xác nhận trước khi có con số "an toàn" (BR-SAFE-09, 10).</summary>
public static class CostGroups
{
    public const string Debt = "debt";
    public const string Fixed = "fixed";
    public const string Irregular = "irregular";
    public const string Saving = "saving";

    public static readonly IReadOnlyList<string> All = [Debt, Fixed, Irregular, Saving];
}

public static class CostGroupStates
{
    public const string Unknown = "unknown";
    public const string None = "none";
    public const string Declared = "declared";

    public static string Of(bool confirmed, bool hasData) => !confirmed ? Unknown : hasData ? Declared : None;
}

/// <param name="Groups">Trạng thái hiệu lực của từng nhóm: <c>unknown</c>, <c>none</c> hoặc <c>declared</c>.</param>
public sealed record CostDeclarationDto(IReadOnlyDictionary<string, string> Groups, long? SavingAmountCents);

public interface ICostDeclarationService
{
    Task<CostDeclarationDto> GetAsync(Guid userId, CancellationToken ct = default);

    /// <summary>Thay TOÀN BỘ: nhóm không có trong <paramref name="confirmed"/> trở về chưa xác nhận.</summary>
    Task<CostDeclarationDto> SetAsync(Guid userId, IReadOnlyCollection<string> confirmed, long? savingAmountCents, CancellationToken ct = default);
}

public class CostDeclarationService : ICostDeclarationService
{
    private const long MaxAmountCents = 100_000_000_000;

    private readonly ICostDeclarationRepository _declarations;
    private readonly ISafeSpendService _safeSpend;

    public CostDeclarationService(ICostDeclarationRepository declarations, ISafeSpendService safeSpend)
    {
        _declarations = declarations;
        _safeSpend = safeSpend;
    }

    public async Task<CostDeclarationDto> GetAsync(Guid userId, CancellationToken ct = default)
        => new((await _safeSpend.GetAsync(userId, ct)).Groups, (await _declarations.GetAsync(userId, ct))?.SavingAmountCents);

    public async Task<CostDeclarationDto> SetAsync(
        Guid userId, IReadOnlyCollection<string> confirmed, long? savingAmountCents, CancellationToken ct = default)
    {
        var failures = new List<ValidationFailure>();
        if (confirmed.Except(CostGroups.All).Any())
        {
            failures.Add(new ValidationFailure(nameof(confirmed), $"Nhóm chi chỉ gồm: {string.Join(", ", CostGroups.All)}."));
        }

        if (savingAmountCents is < 0 or > MaxAmountCents)
        {
            failures.Add(new ValidationFailure(nameof(savingAmountCents), "Số muốn để dành phải từ 0 trở lên."));
        }

        if (failures.Count > 0)
        {
            throw new ValidationException(failures);
        }

        await _declarations.SaveAsync(new UserCostDeclaration
        {
            UserId = userId,
            DebtConfirmed = confirmed.Contains(CostGroups.Debt),
            FixedConfirmed = confirmed.Contains(CostGroups.Fixed),
            IrregularConfirmed = confirmed.Contains(CostGroups.Irregular),
            SavingConfirmed = confirmed.Contains(CostGroups.Saving),
            SavingAmountCents = savingAmountCents,
            UpdatedAt = DateTimeOffset.UtcNow,
        }, ct);
        return await GetAsync(userId, ct);
    }
}
