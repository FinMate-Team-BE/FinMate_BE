using FinMate.Application.Forecasting;
using FluentAssertions;
using Xunit;
using static FinMate.Tests.Unit.Application.Forecasting.ForecastTestData;

namespace FinMate.Tests.Unit.Application.Forecasting;

public class RecurringMatcherTests
{
    [Fact]
    public void FindPayment_PrefersAmountWithinTolerance_ThenOldestTransaction()
    {
        var item = Item("Netflix", 260_000, Today);
        var changed = Debit(Today.AddDays(-3), 330_000, "Netflix");
        var exact = Debit(Today.AddDays(-2), 260_000, "Netflix");
        var later = Debit(Today.AddDays(-1), 260_000, "Netflix");
        RecurringMatcher.FindPayment(item, Today, [later, changed, exact], Rules).Should().Be(exact);
    }

    [Fact]
    public void FindPayment_ChangedPrice_IsStillAPayment()
    {
        var changed = Debit(Today.AddDays(-1), 330_000, "Netflix");
        RecurringMatcher.FindPayment(Item("Netflix", 260_000, Today), Today, [changed], Rules).Should().Be(changed);
    }

    [Theory]
    [InlineData(-15, false)]
    [InlineData(-14, true)]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void FindPayment_MonthlyWindow_HasInclusiveEndpoints(int offset, bool matched)
    {
        var payment = Debit(Today.AddDays(offset), 260_000, "Netflix");
        RecurringMatcher.FindPayment(Item("Netflix", 260_000, Today), Today, [payment], Rules).Should().Be(matched ? payment : null);
    }
}
