using FinMate.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Domain;

/// <summary>Hàm thứ tự duy nhất của sự kiện ngân hàng (Greptile PR #55): khoảng theo độ chính xác, chồng nhau thì so lúc nhận.</summary>
public class BankEventOrderTests
{
    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);
    private static DateTimeOffset At(int h, int m, int s) => new(2026, 11, 20, h, m, s, Vn);

    [Theory]
    [InlineData(10, 0, 29, 10, 0, 30, BankEventOrdering.Before)]   // hai điểm
    [InlineData(10, 0, 31, 10, 0, 30, BankEventOrdering.After)]
    [InlineData(9, 59, 0, 10, 0, 30, BankEventOrdering.Before)]    // cả phút 09:59 kết thúc trước 10:00:30
    [InlineData(10, 1, 0, 10, 0, 30, BankEventOrdering.After)]     // cả phút 10:01 bắt đầu sau
    public void DisjointSpans_AreOrderedByTime_WhateverTheReceivedTimes(int h, int m, int s, int oh, int om, int os, BankEventOrdering expected)
        => BankEventOrder.Compare(At(h, m, s), At(23, 0, 0), At(oh, om, os), At(1, 0, 0)).Should().Be(expected);

    [Fact]
    public void OverlappingSpans_AreOrderedByTheReceivedTime()
    {
        var dateOnly = At(0, 0, 0);
        BankEventOrder.Compare(dateOnly, At(11, 0, 0), At(10, 0, 30), At(10, 1, 0)).Should().Be(BankEventOrdering.After, "chỉ ngày, nhận sau");
        BankEventOrder.Compare(dateOnly, At(9, 0, 0), At(10, 0, 30), At(10, 1, 0)).Should().Be(BankEventOrdering.Before, "chỉ ngày, nhận trước");
        BankEventOrder.Compare(At(10, 0, 0), At(10, 1, 0), At(10, 0, 30), At(10, 1, 0)).Should().Be(BankEventOrdering.Same, "cùng phút, cùng lúc nhận");
        BankEventOrder.Compare(dateOnly, null, At(10, 0, 30), At(10, 1, 0)).Should().Be(BankEventOrdering.Unknown, "thiếu lúc nhận");
    }

    [Fact]
    public void TheCandidateLowerBound_LeavesOutOnlyEventsThatCannotBeAfter()
    {
        var at = At(10, 0, 30);
        var bound = BankEventOrder.EarliestStartOfAnythingAfter(at);
        var dayBefore = new DateTimeOffset(2026, 11, 19, 0, 0, 0, Vn);   // cả ngày 19/11 kết thúc đúng 00:00 ngày 20: không thể sau 10:00:30
        dayBefore.Should().BeBefore(bound, "nằm ngoài cận dưới: SQL bỏ nó");
        BankEventOrder.Compare(dayBefore, At(23, 0, 0), at, At(1, 0, 0)).Should().Be(BankEventOrdering.Before);
        BankEventOrder.Compare(bound, At(23, 0, 0), at, At(1, 0, 0)).Should().NotBe(BankEventOrdering.After, "chưa tới cận dưới thì không thể sau");
    }
}
