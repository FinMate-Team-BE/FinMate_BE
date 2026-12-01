using FinMate.Application.Common;
using FluentValidation;

namespace FinMate.Application.FinancialAccounts.Commands;

/// <summary>
/// Điều chỉnh số dư thủ công (review 2026-12-01, Q1): người dùng đặt số dư ví về đúng số thật khi số ngân hàng sai hoặc khi một giao dịch nhập tay đã
/// bị số ngân hàng "nuốt". Không tạo giao dịch, nên không là chi hay thu ở báo cáo nào.
/// </summary>
/// <param name="TargetBalanceCents">Null = client không gửi (hoặc gõ sai tên trường): bị từ chối, không bao giờ hiểu là 0 (Greptile PR #55).</param>
public record AdjustBalanceCommand(Guid UserId, Guid AccountId, long? TargetBalanceCents);

public interface IAdjustBalanceCommandHandler
{
    Task<Common.Models.FinancialAccountDto> HandleAsync(AdjustBalanceCommand command, CancellationToken ct = default);
}

public class AdjustBalanceCommandValidator : AbstractValidator<AdjustBalanceCommand>
{
    public AdjustBalanceCommandValidator()
    {
        RuleFor(x => x.TargetBalanceCents)
            .NotNull()
            .WithMessage("Thiếu targetBalanceCents (số dư mới).");
        RuleFor(x => x.TargetBalanceCents!.Value)
            .InclusiveBetween(-MoneyLimits.MaxAmountCents, MoneyLimits.MaxAmountCents)
            .When(x => x.TargetBalanceCents is not null)
            .OverridePropertyName(nameof(AdjustBalanceCommand.TargetBalanceCents))
            .WithMessage(MoneyLimits.TooLargeMessage);
    }
}
