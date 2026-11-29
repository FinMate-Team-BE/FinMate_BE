using FinMate.Application.Transactions;
using FinMate.Application.Transactions.Commands;
using FinMate.Domain.Enums;
using FluentAssertions;
using FluentValidation.Results;
using Xunit;

namespace FinMate.Tests.Unit.Application.Transactions;

/// <summary>BR-37: giao dịch phải có ngày phát sinh hợp lệ, server tự kiểm chứ không dựa vào ô chọn ngày của app.</summary>
public class TransactionDateRuleTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 10, 0, 0, TimeSpan.FromHours(7));

    [Theory]
    [InlineData("2026-11-30T10:00:00+07:00", true)]
    [InlineData("2026-12-01T23:59:00+07:00", true)]    // ngày mai: app cho chọn, và lệch múi giờ
    [InlineData("2026-12-01T17:30:00+00:00", false)]   // 00:30 ngày 2/12 giờ VN
    [InlineData("2000-01-01T00:00:00+07:00", true)]
    [InlineData("1999-12-31T23:59:00+07:00", false)]
    [InlineData("0001-01-01T00:00:00+00:00", false)]   // client không gửi ngày
    public void ADateIsValidFrom2000ThroughTomorrowInVietnam(string value, bool valid)
        => TransactionDateRule.IsValid(DateTimeOffset.Parse(value), Now).Should().Be(valid);

    private static bool RejectsDate(ValidationResult result) => result.Errors.Any(e => e.PropertyName == "TransactedAt");

    [Theory]
    [InlineData(0, false)]
    [InlineData(5, true)]
    public void EveryWayOfWritingATransactionChecksTheDate(int daysAhead, bool rejected)
    {
        var at = DateTimeOffset.UtcNow.AddDays(daysAhead);
        var wallet = Guid.NewGuid();

        var manual = new CreateManualTransactionCommandValidator().Validate(new CreateManualTransactionCommand(
            Guid.NewGuid(), wallet, null, 1_000, TransactionType.Debit, at, null, null));
        var update = new UpdateTransactionCommandValidator().Validate(new UpdateTransactionCommand(
            Guid.NewGuid(), Guid.NewGuid(), wallet, null, null, 1_000, TransactionType.Debit, at, null, null));
        var transfer = new CreateTransferCommandValidator().Validate(new CreateTransferCommand(
            Guid.NewGuid(), wallet, Guid.NewGuid(), 1_000, at, null));

        new[] { RejectsDate(manual), RejectsDate(update), RejectsDate(transfer) }.Should().AllBeEquivalentTo(rejected);
    }
}
