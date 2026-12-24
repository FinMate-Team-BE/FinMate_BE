using FinMate.Application.Loans;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Loans;

public class LoanInterestTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1, 0)]
    [InlineData(365, 1)]
    public void Accrued_UsesElapsedDaysAndFloorsFractionalCents(int elapsedDays, long expected)
    {
        var start = new DateOnly(2026, 1, 1);
        var loan = new Loan { PrincipalCents = 100, InterestRatePercentYear = 1, StartDate = start };
        LoanInterest.Accrued(loan, start.AddDays(elapsedDays)).Should().Be(expected);
    }

    [Theory]
    [InlineData("deleted")]
    [InlineData("future")]
    public void Accrued_IgnoresDeletedAndFutureEntries(string ignoredKind)
    {
        var start = new DateOnly(2026, 1, 1);
        var loan = new Loan { PrincipalCents = 36_500_000, InterestRatePercentYear = 10, StartDate = start };
        var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.FromHours(7));
        loan.Repayments.Add(new LoanRepayment { Kind = LoanEntryKind.Principal, AmountCents = 36_500_000, PaidAt = at });
        loan.Repayments.Add(new LoanRepayment { Kind = LoanEntryKind.Repayment, AmountCents = 36_500_000,
            PaidAt = at.AddDays(ignoredKind == "future" ? 101 : 10), DeletedAt = ignoredKind == "deleted" ? at.AddDays(11) : null });
        LoanInterest.Accrued(loan, start.AddDays(100)).Should().Be(1_000_000);
    }
    [Fact]
    public void Interest_SimpleDaily_OnOutstandingPrincipal()
    {
        var start = new DateOnly(2026, 1, 1);
        var loan = new Loan { PrincipalCents = 36_500_000, InterestRatePercentYear = 10, StartDate = start };

        // 100 ngày, chưa trả: 36.5tr × 10% / 365 × 100 = 1.000.000
        LoanInterest.Accrued(loan, start.AddDays(100)).Should().Be(1_000_000);
    }

    [Fact]
    public void Interest_ARepayment_ReducesTheOutstandingFromItsDate()
    {
        var start = new DateOnly(2026, 1, 1);
        var loan = new Loan { PrincipalCents = 36_500_000, InterestRatePercentYear = 10, StartDate = start };

        // Trả 18.25tr vào ngày 100: 100 ngày đầu 1.000.000, 100 ngày sau trên gốc còn một nửa = 500.000
        loan.Repayments.Add(new LoanRepayment { AmountCents = 18_250_000, PaidAt = new DateTimeOffset(2026, 4, 11, 12, 0, 0, TimeSpan.Zero) });
        LoanInterest.Accrued(loan, new DateOnly(2026, 4, 11).AddDays(100)).Should().Be(1_500_000);
    }

    [Fact]
    public void Interest_ZeroRate_ReturnsZero()
    {
        var start = new DateOnly(2026, 1, 1);
        var loan = new Loan { PrincipalCents = 36_500_000, InterestRatePercentYear = 0, StartDate = start };

        LoanInterest.Accrued(loan, start.AddDays(100)).Should().Be(0);
    }

    [Fact]
    public void Interest_ASecondDisbursement_RaisesTheOutstandingFromItsDate()
    {
        var loan = new Loan { PrincipalCents = 73_000_000, StartDate = new(2026, 9, 1) };
        loan.Repayments.Add(new LoanRepayment { Kind = LoanEntryKind.Principal, AmountCents = 36_500_000, PaidAt = new(2026, 9, 1, 0, 0, 0, TimeSpan.FromHours(7)) });
        loan.Repayments.Add(new LoanRepayment { Kind = LoanEntryKind.Principal, AmountCents = 36_500_000, PaidAt = new(2026, 10, 1, 0, 0, 0, TimeSpan.FromHours(7)) });
        loan.InterestRatePercentYear = 10;

        // 30 ngày trên 36,5tr (10.000/ngày) rồi 30 ngày trên 73tr (20.000/ngày).
        LoanInterest.Accrued(loan, new DateOnly(2026, 10, 31)).Should().Be(30 * 10_000 + 30 * 20_000);
    }
}
