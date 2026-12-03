using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FluentValidation;

namespace FinMate.Application.FinancialAccounts.Commands;

/// <summary>
/// Ghi số dư mới, dời mốc số dư ngân hàng tới thời điểm điều chỉnh (sự kiện ngân hàng cũ hơn coi như đã gồm; thông báo mới hơn lấy số như thường),
/// ghi audit (ví, số dư cũ, số dư mới), tất cả trong MỘT lần lưu. Không
/// nhận ghi chú (quyết định 2026-12-01). Ví có <c>xmin</c>: một lượt đổi số dư khác chạy cùng lúc làm lượt này thử lại trên số mới
/// (<c>RetryingAdjustBalanceCommandHandler</c>).
/// </summary>
public class AdjustBalanceCommandHandler : IAdjustBalanceCommandHandler
{
    private readonly IFinancialAccountRepository _accounts;
    private readonly IAuditLogService _audit;
    private readonly IValidator<AdjustBalanceCommand> _validator;
    private readonly IForecastAlertTrigger? _forecastAlerts;

    public AdjustBalanceCommandHandler(
        IFinancialAccountRepository accounts, IAuditLogService audit, IValidator<AdjustBalanceCommand> validator, IForecastAlertTrigger? forecastAlerts = null)
    {
        _accounts = accounts;
        _audit = audit;
        _validator = validator;
        _forecastAlerts = forecastAlerts;
    }

    public async Task<FinancialAccountDto> HandleAsync(AdjustBalanceCommand command, CancellationToken ct = default)
    {
        await _validator.ValidateAndThrowAsync(command, ct);

        var account = await _accounts.GetByIdAsync(command.AccountId, command.UserId, ct)
            ?? throw new NotFoundException("FinancialAccount", command.AccountId);

        var now = DateTimeOffset.UtcNow;
        var oldBalance = account.BalanceCents;
        account.BalanceCents = command.TargetBalanceCents!.Value;   // validator đã chặn null
        account.AnchorAtAdjustment(now);   // F3: không xoá mốc; sự kiện ngân hàng cũ hơn coi như đã gồm trong số vừa đặt
        account.UpdatedAt = now;

        // LogAsync gọi SaveChanges của cùng DbContext: số dư, mốc và dòng audit vào DB cùng một lần.
        await _audit.LogAsync(
            AuditEvents.FinancialAccountBalanceAdjusted,
            command.UserId,
            metadata: new { accountId = account.Id, oldBalanceCents = oldBalance, newBalanceCents = account.BalanceCents },
            ct: ct);

        if (_forecastAlerts is not null)
        {
            await _forecastAlerts.UserChangedAsync(command.UserId, ct);
        }

        return new FinancialAccountDto(
            account.Id,
            account.AccountType.ToString(),
            account.AccountName,
            account.PackageName,
            account.IsMonitored,
            account.BalanceCents,
            account.ProviderConfig?.DisplayName,
            account.CreatedAt);
    }
}
