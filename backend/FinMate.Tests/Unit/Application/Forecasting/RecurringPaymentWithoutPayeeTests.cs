using FinMate.Application.Forecasting;
using FinMate.Application.SafeSpend;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

/// <summary>
/// BR-SAFE-26: hóa đơn định kỳ đã trả không được trừ lần nữa vào chi sinh hoạt, kể cả khi khoản không ghi người nhận (giao dịch ghi tay
/// thường không có tên cửa hàng) hoặc chỉ có liên kết "đã trả". Today = 2026-11-02; khoản tháng ngày 5.
/// </summary>
public class RecurringPaymentWithoutPayeeTests
{
    private static readonly Guid Housing = Guid.NewGuid();
    private static readonly DateOnly[] PaidDays = [new(2026, 8, 5), new(2026, 9, 5), new(2026, 10, 5)];

    private static RecurringItemView Rent(Guid? category) =>
        Item("tiền nhà", 5_000_000, new DateOnly(2026, 11, 5)) with { CounterpartyKey = null, CategoryId = category };

    private static ForecastTransaction Paid(DateOnly day, long amount = 5_000_000, Guid? category = null) =>
        Debit(day, amount) with { CategoryId = category ?? Housing };

    private static long Living(IReadOnlyList<ForecastTransaction> rows, params RecurringItemView[] items)
        => SafeSpendComponents.LivingSpent(rows, items, Rules);

    [Fact]
    public void RentWithoutPayee_IsNotCountedAgainAsLivingSpending()
    {
        var food = Debit(new DateOnly(2026, 10, 6), 45_000) with { CategoryId = Guid.NewGuid() };
        var rows = PaidDays.Select(d => Paid(d)).Append(food).ToList();

        Living(rows, Rent(Housing)).Should().Be(45_000);
    }

    [Fact]
    public void OnlyOnePaymentPerPeriodIsClaimed()
    {
        var rows = new[] { Paid(new DateOnly(2026, 10, 5)), Paid(new DateOnly(2026, 10, 7)) };

        Living(rows, Rent(Housing)).Should().Be(5_000_000, "mua thêm cùng số tiền trong cùng kỳ vẫn là chi thường");
    }

    [Fact]
    public void DifferentAmountOrCategory_OrAnItemWithoutCategory_StaysLivingSpending()
    {
        var day = new DateOnly(2026, 10, 5);

        Living([Paid(day, 5_100_000)], Rent(Housing)).Should().Be(5_100_000, "luật cố ý chặt: đúng số tiền mới tự nhận");
        Living([Paid(day, category: Guid.NewGuid())], Rent(Housing)).Should().Be(5_000_000);
        Living([Paid(day)], Rent(null)).Should().Be(5_000_000);
    }

    [Fact]
    public void ALinkedPayment_IsExcludedOnlyWhileItsItemIsInTheList()
    {
        var rent = Rent(null);
        var linked = Debit(new DateOnly(2026, 10, 20), 5_300_000) with { PaidRecurringItemId = rent.Id };

        Living([linked], rent).Should().Be(0);
        Living([linked]).Should().Be(5_300_000, "khoản đã huỷ không còn bị trừ ở chi cố định nên tiền phải nằm lại trong chi sinh hoạt");
    }

    [Fact]
    public void APeriodWithALinkedPayment_DoesNotClaimASecondOne()
    {
        var rent = Rent(Housing);
        var linked = Paid(new DateOnly(2026, 10, 5)) with { PaidRecurringItemId = rent.Id };
        var other = Paid(new DateOnly(2026, 10, 6));

        Living([linked, other], rent).Should().Be(5_000_000);
    }

    [Fact]
    public void TheForecastSeesTheDueDateAsPaid()
    {
        var payment = Paid(new DateOnly(2026, 11, 2));

        RecurringMatcher.FindPayment(Rent(Housing), new DateOnly(2026, 11, 5), [payment], Rules).Should().Be(payment);
        RecurringMatcher.FindPayment(Rent(Housing) with { Direction = RecurringDirection.Inflow }, new DateOnly(2026, 11, 5), [payment], Rules)
            .Should().BeNull();
    }

    // ---- Dự báo số dư theo v3 (forecast.method mặc định): luật cũ, chỉ khớp theo người nhận; chi an toàn luôn dùng luật BR-SAFE-26 ở trên. ----

    private static readonly ForecastRules V3 = Rules with { LinkedRecurringPayments = false };

    [Fact]
    public void UnderV3_APayeelessOrLinkedPaymentIsNotRecognised()
    {
        var rent = Rent(Housing);
        var paid = Paid(new DateOnly(2026, 10, 5));
        var linked = Debit(new DateOnly(2026, 10, 20), 5_300_000) with { PaidRecurringItemId = rent.Id };

        RecurringPaymentFilter.For([paid, linked], [rent], V3).IsPayment(paid).Should().BeFalse("v3 chỉ khớp theo người nhận");
        RecurringPaymentFilter.For([paid, linked], [rent], V3).IsPayment(linked).Should().BeFalse("v3 chưa có luật liên kết");
        RecurringMatcher.FindPayment(rent, new DateOnly(2026, 11, 5), [Paid(new DateOnly(2026, 11, 2))], V3).Should().BeNull();
    }

    [Fact]
    public void UnderV6_TheSameTransactionsAreRecognised()
    {
        var rent = Rent(Housing);
        var paid = Paid(new DateOnly(2026, 10, 5));
        var linked = Debit(new DateOnly(2026, 10, 20), 5_300_000) with { PaidRecurringItemId = rent.Id };

        Rules.LinkedRecurringPayments.Should().BeTrue("mặc định của ForecastRules là luật mới, để chi an toàn và các nơi khác không đổi");
        RecurringPaymentFilter.For([paid, linked], [rent], Rules).IsPayment(paid).Should().BeTrue();
        RecurringPaymentFilter.For([paid, linked], [rent], Rules).IsPayment(linked).Should().BeTrue();
    }
}
