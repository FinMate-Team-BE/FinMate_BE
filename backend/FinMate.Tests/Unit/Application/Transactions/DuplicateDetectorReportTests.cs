using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions.Duplicates;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class DuplicateDetectorReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 13, 5, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> MarkCases => UnitReportCaseData.Ids("Function193", typeof(DuplicateDetectorReportTests).FullName!);
    public static IEnumerable<object[]> SuggestCases => UnitReportCaseData.Ids("Function194", typeof(DuplicateDetectorReportTests).FullName!);

    [Theory]
    [MemberData(nameof(MarkCases))]
    public async Task MarkSuspectedAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Mock<ITransactionRepository> repository = Repository(userId, [], []);
        Transaction transaction = new()
        {
            Id = Guid.NewGuid(), UserId = userId, FinancialAccountId = Guid.NewGuid(), AmountCents = 50_000, Source = TransactionSource.Notification,
            TransactionType = Enum.Parse<TransactionType>(d.InputString("transactionType")), TransactedAt = T0, CreatedAt = T0,
            Relation = d.InputNullableString("relation") is { } relation ? Enum.Parse<TransactionRelation>(relation) : null,
            DeletedAt = d.InputBool("deleted") ? T0 : null,
        };
        DuplicateMatch match = await Detector(repository).MarkSuspectedAsync(transaction, null);
        match.Should().BeSameAs(DuplicateMatch.None);
        transaction.DuplicateStatus.Should().BeNull();
        transaction.DuplicateOfTransactionId.Should().BeNull();
        repository.Verify(r => r.ListDuplicateCandidatesAsync(It.IsAny<DuplicateCandidateQuery>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [MemberData(nameof(SuggestCases))]
    public async Task SuggestForInputAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Guid accountId = Guid.Parse(d.InputString("accountId"));
        long amount = d.Input.GetProperty("amountCents").GetInt64();
        List<DuplicateCandidateRow> rows = [];
        List<Transaction> stored = [];
        if (d.InputNullableString("candidateSource") is { } candidateSource)
        {
            Guid candidateId = Guid.NewGuid();
            TransactionSource source = Enum.Parse<TransactionSource>(candidateSource);
            rows.Add(new DuplicateCandidateRow(new DuplicateProbe(candidateId, source, TransactionType.Debit, amount, T0.AddMinutes(-1), T0.AddMinutes(-1), accountId,
                null, null, null, null, false, false, null, null), null, null));
            stored.Add(new Transaction { Id = candidateId, UserId = userId, AmountCents = amount, TransactedAt = T0.AddMinutes(-1), Source = source, MerchantName = "Phở" });
        }
        Mock<ITransactionRepository> repository = Repository(userId, rows, stored);
        DuplicateInput input = new(userId, Enum.Parse<TransactionSource>(d.InputString("inputSource")), TransactionType.Debit, amount, T0, accountId, null);
        DuplicateSuggestion suggestion = await Detector(repository).SuggestForInputAsync(input);
        int items = d.Expected.GetProperty("items").GetInt32();
        if (items == 0)
        {
            suggestion.Should().BeSameAs(DuplicateSuggestion.None);
        }
        else
        {
            suggestion.Items.Should().HaveCount(items);
            suggestion.Items[0].Should().Be(DuplicateDetector.Describe(stored[0]));
            suggestion.MarksSuspected.Should().Be(d.Expected.GetProperty("marksSuspected").GetBoolean());
        }
        repository.Verify(r => r.ListDuplicateCandidatesAsync(It.IsAny<DuplicateCandidateQuery>(), It.IsAny<CancellationToken>()),
            amount > 0 ? Times.Once() : Times.Never());
        repository.Verify(r => r.ListByIdsAsync(userId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>()), items > 0 ? Times.Once() : Times.Never());
    }

    private static Mock<ITransactionRepository> Repository(Guid userId, IReadOnlyList<DuplicateCandidateRow> rows, IReadOnlyList<Transaction> stored)
    {
        Mock<ITransactionRepository> repository = new();
        repository.Setup(r => r.ListDuplicateCandidatesAsync(It.Is<DuplicateCandidateQuery>(q => q.UserId == userId), It.IsAny<CancellationToken>())).ReturnsAsync(rows);
        repository.Setup(r => r.ListByIdsAsync(userId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(stored);
        return repository;
    }

    private static DuplicateDetector Detector(Mock<ITransactionRepository> repository)
    {
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        return new DuplicateDetector(repository.Object, config.Object);
    }
}
