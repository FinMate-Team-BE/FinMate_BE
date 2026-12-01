using FinMate.Application.Common;
using FluentValidation;

namespace FinMate.Application.FinancialAccounts.Commands;

/// <summary>
/// Điều chỉnh số dư thủ công (review 2026-12-01, Q1): người dùng đặt số dư ví về đúng số thật khi số ngân hàng sai hoặc khi một giao dịch nhập tay đã
/// bị số ngân hàng "nuốt". Không tạo giao dịch, nên không là chi hay thu ở báo cáo nào.
/// </summary>
public record AdjustBalanceCommand(Guid UserId, Guid AccountId, long TargetBalanceCents, string? Note);

public interface IAdjustBalanceCommandHandler
{
    Task<Common.Models.FinancialAccountDto> HandleAsync(AdjustBalanceCommand command, CancellationToken ct = default);
}

public class AdjustBalanceCommandValidator : AbstractValidator<AdjustBalanceCommand>
{
    public AdjustBalanceCommandValidator()
    {
        RuleFor(x => x.TargetBalanceCents)
            .InclusiveBetween(-MoneyLimits.MaxAmountCents, MoneyLimits.MaxAmountCents)
            .WithMessage(MoneyLimits.TooLargeMessage);
        RuleFor(x => x.Note)
            .Must(n => n is not null && n.Trim().Length is >= 3 and <= 200)
            .WithMessage("Ghi chú điều chỉnh phải từ 3 đến 200 ký tự.");
    }
}
