using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions.Commands;
using FinMate.Application.Transactions.Transfers;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class NotTransferReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset EarlierDismissal = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function190", typeof(NotTransferReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Transaction current = Row(userId, d.InputString("currentType"), d.InputBool("currentAlreadyDismissed"));
        Transaction? paired = d.InputNullableString("pairedType") is { } pairedType ? Row(userId, pairedType, d.InputBool("pairedAlreadyDismissed")) : null;
        Mock<ITransactionRepository> repository = new();
        repository.Setup(r => r.GetByIdAsync(current.Id, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("transactionExists") ? current : null);
        Mock<ITransferSuggestions> suggestions = new();
        suggestions.Setup(s => s.ForOneAsync(userId, current, It.IsAny<CancellationToken>()))
            .ReturnsAsync(paired is null ? null : new TransferSuggestion(default, null, paired.Id, null, null, current.AmountCents, null, []));
        Dictionary<Guid, Transaction> locked = new() { [current.Id] = current };
        if (paired is not null) locked[paired.Id] = paired;
        IReadOnlyCollection<Guid>? lockedIds = null;
        repository.Setup(r => r.RunWithTransactionsLockedAsync(userId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<Func<IReadOnlyDictionary<Guid, Transaction>, Task<Transaction>>>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, IReadOnlyCollection<Guid> ids, Func<IReadOnlyDictionary<Guid, Transaction>, Task<Transaction>> work, CancellationToken _) =>
            {
                lockedIds = ids;
                if (d.InputBool("deletedInsideLock")) current.DeletedAt = EarlierDismissal;
                return work(locked);
            });
        NotTransferCommandHandler handler = new(repository.Object, suggestions.Object);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        Func<Task<TransactionDto>> act = () => handler.HandleAsync(new NotTransferCommand(userId, current.Id));
        if (d.ExpectedString("outcome") != "Success")
        {
            await act.Should().ThrowAsync<NotFoundException>();
            repository.Verify(r => r.UpdateAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        TransactionDto dto = await act();
        dto.Id.Should().Be(current.Id);
        lockedIds.Should().BeEquivalentTo(paired is null ? new[] { current.Id } : new[] { current.Id, paired.Id });
        AssertDismissal(current, d.Expected.GetProperty("currentDismissal").GetString()!, before);
        if (paired is not null) AssertDismissal(paired, d.Expected.GetProperty("pairedDismissal").GetString()!, before);
        repository.Verify(r => r.UpdateAsync(current, It.IsAny<CancellationToken>()), Times.Once);
    }

    private static Transaction Row(Guid userId, string type, bool dismissed) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, AmountCents = 100_000, TransactionType = Enum.Parse<TransactionType>(type),
        TransferDismissedAt = dismissed ? EarlierDismissal : null,
    };

    private static void AssertDismissal(Transaction row, string expected, DateTimeOffset before)
    {
        if (expected == "new")
        {
            row.TransferDismissedAt.Should().NotBeNull().And.BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
            row.UpdatedAt.Should().Be(row.TransferDismissedAt!.Value);
        }
        else if (expected == "unchanged") row.TransferDismissedAt.Should().Be(EarlierDismissal);
        else row.TransferDismissedAt.Should().BeNull();
    }
}
