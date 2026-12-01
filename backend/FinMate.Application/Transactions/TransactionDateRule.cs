using FinMate.Application.Common;
using FluentValidation;
using FluentValidation.Results;

namespace FinMate.Application.Transactions;

/// <summary>
/// BR-37: ngày phát sinh hợp lệ nằm từ 01/01/2000 tới hết NGÀY MAI theo giờ Việt Nam (app cho chọn ngày mai; đồng hồ và múi giờ máy có thể lệch).
/// Client không gửi ngày thì thành năm 0001 và bị từ chối. Giao dịch cũ chờ đồng bộ vẫn qua.
/// </summary>
public static class TransactionDateRule
{
    public const string Message = "Ngày giao dịch phải từ 01/01/2000 đến không quá ngày mai.";
    private static readonly DateOnly Earliest = new(2000, 1, 1);

    // Chặn năm trước khi đổi múi giờ: giá trị sát biên của DateTimeOffset đổi múi giờ sẽ ném lỗi.
    public static bool IsValid(DateTimeOffset value, DateTimeOffset now)
        => value.Year is >= 1999 and <= 9000
            && VietnamTime.DateOf(value) is var date && date >= Earliest && date <= VietnamTime.DateOf(now).AddDays(1);

    public static IRuleBuilderOptions<T, DateTimeOffset> MustBeTransactionDate<T>(this IRuleBuilder<T, DateTimeOffset> rule)
        => rule.Must(value => IsValid(value, DateTimeOffset.UtcNow)).WithMessage(Message);

    /// <summary>Cho đường ghi không đi qua validator của giao dịch (sổ vay).</summary>
    public static void Ensure(DateTimeOffset value, DateTimeOffset now)
    {
        if (!IsValid(value, now))
        {
            throw new ValidationException([new ValidationFailure("TransactedAt", Message)]);
        }
    }
}
