namespace FinMate.Application.NetWorth;

public sealed record NetWorthWalletDto(Guid Id, string Name, string AccountType, long BalanceCents);

/// <param name="RemainingCents">Gốc còn lại, không cộng lãi.</param>
public sealed record NetWorthReceivableDto(Guid LoanId, string Title, string Counterparty, long RemainingCents, DateOnly? DueDate);

/// <param name="Counted">false = trùng với một khoản trả góp nên không cộng vào tổng nợ.</param>
public sealed record NetWorthLoanDebtDto(
    Guid LoanId, string Title, string Counterparty, long RemainingCents, DateOnly? DueDate, bool Counted, Guid? DuplicateOfRecurringItemId);

/// <param name="RemainingCents">Ước tính = số kỳ còn lại × số tiền mỗi kỳ hiện tại.</param>
public sealed record NetWorthInstallmentDto(
    Guid RecurringItemId, string Name, long AmountCents, int RemainingPeriods, long RemainingCents, string Status);

/// <summary>Tài sản ròng tính lúc đọc (BR-19, BR-20, BR-21). <paramref name="NetWorthCents"/> có thể âm.</summary>
public sealed record NetWorthDto(
    long WalletsCents,
    long ReceivablesCents,
    long TotalAssetsCents,
    long LoanDebtCents,
    long InstallmentDebtCents,
    long TotalLiabilitiesCents,
    long NetWorthCents,
    IReadOnlyList<NetWorthWalletDto> Wallets,
    IReadOnlyList<NetWorthReceivableDto> Receivables,
    IReadOnlyList<NetWorthLoanDebtDto> LoanDebts,
    IReadOnlyList<NetWorthInstallmentDto> InstallmentDebts,
    IReadOnlyList<string> Warnings);
