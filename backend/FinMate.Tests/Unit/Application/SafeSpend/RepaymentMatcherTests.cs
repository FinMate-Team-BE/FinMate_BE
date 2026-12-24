using FinMate.Application.Forecasting;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.SafeSpend;

/// <summary>
/// BR-SAFE-04: luật ghép DUY NHẤT giữa khoản vay đến hạn và lần đến hạn của khoản trả góp. Mỗi khoản vay (hạn tăng dần) ghép với một lần chưa ghép có đúng
/// số tiền và có cửa sổ trả (theo NGÀY ĐẾN HẠN GỐC) chứa hạn khoản vay, gần hạn nhất trước; lần đó bị tiêu thụ. Cửa sổ: tuần −3 / tháng −14 ngày, sau +grace.
/// </summary>
public class RepaymentMatcherTests
{
    private const int Grace = 5;
    private static readonly Guid Weekly = Guid.NewGuid();
    private static readonly Guid Monthly = Guid.NewGuid();

    private static InstallmentOccurrence W(int day, long amount = 2_000_000) => new(Weekly, new DateOnly(2026, 11, day), amount, RecurringCadence.Weekly);
    private static InstallmentOccurrence M(int month, int day, long amount = 2_000_000) => new(Monthly, new DateOnly(2026, month, day), amount, RecurringCadence.Monthly);
    private static SpendableLoanDto L(int month, int day, long amount = 2_000_000) => new(Guid.NewGuid(), new DateOnly(2026, month, day), "Trả nợ", amount);

    public static TheoryData<string, InstallmentOccurrence[], SpendableLoanDto[], int, long> Cases => new()
    {
        // tên, các lần đến hạn, các khoản vay, số lần ghép, tổng khoản vay KHÔNG ghép được
        { "hai lần tuần, hai khoản vay đúng ngày", [W(22), W(29)], [L(11, 22), L(11, 29)], 2, 0 },
        { "một khoản vay", [W(22), W(29)], [L(11, 22)], 1, 0 },
        { "ba khoản vay cho hai lần", [W(22), W(29)], [L(11, 22), L(11, 29), L(11, 29)], 2, 2_000_000 },
        { "khoản vay ngoài mọi cửa sổ", [W(22), W(29)], [L(12, 15)], 0, 2_000_000 },
        { "Greptile #51-1: hai khoản vay cùng 23/11, chỉ lần 22/11 khớp", [W(22), W(29)], [L(11, 23), L(11, 23)], 1, 2_000_000 },
        { "Greptile #51-2: theo ngày gốc 1/11, không theo ngày bị dời", [M(11, 1)], [L(11, 1)], 1, 0 },
        { "khác số tiền không ghép", [M(11, 25)], [L(11, 26, 2_000_001)], 0, 2_000_001 },
        { "khoản tháng chỉ ghép một khoản vay", [M(11, 25)], [L(11, 26), L(11, 27)], 1, 2_000_000 },
        { "trong cửa sổ trước hạn 14 ngày", [M(11, 25)], [L(11, 11)], 1, 0 },
        { "quá cửa sổ sau hạn (grace 5)", [M(11, 25)], [L(12, 1)], 0, 2_000_000 },
        { "gần hạn nhất thắng khi hai cửa sổ chồng nhau", [W(22), W(29)], [L(11, 27), L(11, 22)], 2, 0 },
    };

    [Theory]
    [MemberData(nameof(CaseNames))]
    public void MatchesOneLoanToOneOccurrenceByItsOriginalDueDate(string name)
    {
        var row = Cases.Single(r => (string)r[0] == name);
        var occurrences = (InstallmentOccurrence[])row[1];
        var loans = (SpendableLoanDto[])row[2];
        var matched = (int)row[3];
        var unmatchedTotal = (long)row[4];
        var result = RepaymentMatcher.Match(occurrences, loans, Grace);

        result.MatchedCount.Should().Be(matched, name);
        result.UnmatchedLoans.Sum(l => l.AmountCents).Should().Be(unmatchedTotal, name);
    }

    public static IEnumerable<object[]> CaseNames => Cases.Select(r => new[] { r[0] });
}
