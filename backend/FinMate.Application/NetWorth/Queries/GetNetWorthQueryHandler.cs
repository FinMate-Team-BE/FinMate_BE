using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.NetWorth.Queries;

/// <summary>
/// Tổng tài sản = số dư MỌI ví + gốc còn phải thu (BR-19). Tổng nợ = gốc đi vay còn lại + trả góp còn lại (BR-20). Ròng = hiệu hai số (BR-21).
/// Không tính mục tiêu tiết kiệm (tiền vẫn nằm trong ví, cộng nữa là đếm hai lần), quỹ nhóm, lãi chưa trả và tài sản khác.
/// </summary>
public class GetNetWorthQueryHandler : IGetNetWorthQueryHandler
{
    private readonly IFinancialAccountRepository _accounts;
    private readonly ILoanRepository _loans;
    private readonly IRecurringItemRepository _items;
    private readonly ISystemConfigProvider _config;

    public GetNetWorthQueryHandler(
        IFinancialAccountRepository accounts, ILoanRepository loans, IRecurringItemRepository items, ISystemConfigProvider config)
    {
        _accounts = accounts;
        _loans = loans;
        _items = items;
        _config = config;
    }

    public async Task<NetWorthDto> HandleAsync(GetNetWorthQuery query, CancellationToken ct = default)
    {
        var wallets = (await _accounts.GetListByUserAsync(query.UserId, ct))
            .Select(a => new NetWorthWalletDto(a.Id, a.AccountName, a.AccountType.ToString(), a.BalanceCents))
            .ToList();
        var loans = LoanForecast.Live(await _loans.ListOpenAsync(query.UserId, ct))
            .OrderBy(l => l.DueDate ?? DateOnly.MaxValue).ThenBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .ToList();
        var installments = Installments(await _items.ListAsync(query.UserId, null, ct));
        var graceDays = ForecastRules.From((await _config.GetAsync(ct)).Document.Forecast).OverdueGraceDays;

        var receivables = loans.Where(l => l.Direction == LoanDirection.Lend)
            .Select(l => new NetWorthReceivableDto(l.Id, l.Title, l.Counterparty, LoanForecast.Remaining(l), l.DueDate))
            .ToList();
        var duplicates = Duplicates(loans.Where(l => l.Direction == LoanDirection.Borrow).ToList(), installments, graceDays);
        var loanDebts = loans.Where(l => l.Direction == LoanDirection.Borrow)
            .Select(l => ToDebt(l, duplicates.TryGetValue(l.Id, out var itemId) ? itemId : null))
            .ToList();

        return Summarize(wallets, receivables, loanDebts, installments.Select(i => i.Dto).ToList());
    }

    private static List<(RecurringItem Item, NetWorthInstallmentDto Dto)> Installments(IReadOnlyList<RecurringItem> items)
    {
        var today = VietnamTime.DateOf(DateTimeOffset.UtcNow);
        return items
            .Where(i => i.Direction == RecurringDirection.Outflow && i.TotalOccurrences is not null
                && i.Status is RecurringStatus.Active or RecurringStatus.Paused)
            .Select(i => (Item: i, Progress: InstallmentProgress.Of(i, today)))
            .Where(x => x.Progress.Remaining > 0)
            .OrderBy(x => x.Item.NextDueDate).ThenBy(x => x.Item.CreatedAt).ThenBy(x => x.Item.Id)
            .Select(x => (x.Item, new NetWorthInstallmentDto(
                x.Item.Id, x.Item.Name, x.Item.AmountCents, x.Progress.Remaining!.Value, x.Progress.RemainingAmountCents!.Value,
                RecurringItemMapping.Text(x.Item.Status))))
            .ToList();
    }

    /// <summary>
    /// Khoản đi vay đã được ghi thêm dưới dạng trả góp: id khoản vay → id khoản trả góp. Mỗi khoản trả góp chỉ nhận một khoản vay. Chỉ hai dấu hiệu,
    /// không đoán thêm. Lượt "đúng một kỳ" chạy trước vì số nó loại nhỏ hơn: khi mơ hồ thì không được báo nợ thấp đi.
    /// </summary>
    private static Dictionary<Guid, Guid> Duplicates(
        List<Loan> borrowed, List<(RecurringItem Item, NetWorthInstallmentDto Dto)> installments, int graceDays)
    {
        var matches = new Dictionary<Guid, Guid>();
        var unmatched = installments.ToList();
        Match((loan, i) => loan.DueDate is { } due
            && SafeSpendComponents.IsSameRepayment(i.Item, LoanForecast.Remaining(loan), due, graceDays));
        Match((loan, i) => LoanForecast.Remaining(loan) == i.Dto.RemainingCents);
        return matches;

        void Match(Func<Loan, (RecurringItem Item, NetWorthInstallmentDto Dto), bool> same)
        {
            foreach (var loan in borrowed.Where(l => !matches.ContainsKey(l.Id)))
            {
                var index = unmatched.FindIndex(i => same(loan, i));
                if (index >= 0)
                {
                    matches[loan.Id] = unmatched[index].Item.Id;
                    unmatched.RemoveAt(index);
                }
            }
        }
    }

    private static NetWorthLoanDebtDto ToDebt(Loan loan, Guid? duplicateOf)
        => new(loan.Id, loan.Title, loan.Counterparty, LoanForecast.Remaining(loan), loan.DueDate, duplicateOf is null, duplicateOf);

    private static NetWorthDto Summarize(
        List<NetWorthWalletDto> wallets, List<NetWorthReceivableDto> receivables, List<NetWorthLoanDebtDto> loanDebts,
        List<NetWorthInstallmentDto> installments)
    {
        var walletTotal = wallets.Sum(w => w.BalanceCents);
        var receivableTotal = receivables.Sum(r => r.RemainingCents);
        var loanTotal = loanDebts.Where(l => l.Counted).Sum(l => l.RemainingCents);
        var installmentTotal = installments.Sum(i => i.RemainingCents);
        var assets = walletTotal + receivableTotal;
        var liabilities = loanTotal + installmentTotal;
        string[] warnings = loanDebts.Any(l => !l.Counted) ? [SafeSpendWarnings.PossibleDuplicateDebt] : [];
        return new NetWorthDto(
            walletTotal, receivableTotal, assets, loanTotal, installmentTotal, liabilities, assets - liabilities,
            wallets, receivables, loanDebts, installments, warnings);
    }
}
