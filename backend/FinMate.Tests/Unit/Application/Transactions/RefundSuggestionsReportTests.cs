using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Forecasting;
using FinMate.Application.Transactions.Refunds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class RefundSuggestionsReportTests(ITestOutputHelper output)
{
    private static readonly DateTimeOffset At = new(2026, 11, 2, 5, 0, 0, TimeSpan.Zero);

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function198", typeof(RefundSuggestionsReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task SuggestAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Guid accountId = Guid.Parse(d.InputString("accountId"));
        Guid providerId = Guid.Parse(d.InputString("providerConfigId"));
        Transaction moneyIn = new()
        {
            Id = d.InputBool("unsaved") ? Guid.Empty : Guid.NewGuid(), UserId = userId, AmountCents = 40_000, TransactedAt = At,
            TransactionType = Enum.Parse<TransactionType>(d.InputString("transactionType")), MerchantName = d.InputNullableString("merchantName"),
            FinancialAccountId = accountId, FinancialAccount = new FinancialAccount { Id = accountId, ProviderConfigId = providerId },
        };
        Category food = new() { Id = Guid.NewGuid(), Name = "Ăn uống" };
        List<RefundCandidate> candidates = Enumerable.Range(0, d.Input.GetProperty("candidates").GetInt32())
            .Select(i => new RefundCandidate(new Transaction
            {
                Id = Guid.NewGuid(), AmountCents = 100_000 + i, MerchantName = "Shopee", CategoryId = food.Id, Category = food,
                FinancialAccountId = accountId, TransactedAt = At.AddDays(-1 - i),
            }, 10_000, 90_000 + i)).ToList();
        RefundCandidateQuery? query = null;
        Mock<ITransactionRepository> transactions = new();
        transactions.Setup(t => t.FindRefundCandidatesAsync(It.IsAny<RefundCandidateQuery>(), It.IsAny<CancellationToken>()))
            .Callback<RefundCandidateQuery, CancellationToken>((q, _) => query = q).ReturnsAsync(candidates);
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        RefundSuggestions service = new(transactions.Object, new Mock<INotificationLogRepository>().Object, config.Object);
        IReadOnlyList<RefundSuggestionDto> result = await service.SuggestAsync(userId, moneyIn, Enum.Parse<TransactionRelation>(d.InputString("hint")));
        if (moneyIn.TransactionType != TransactionType.Credit)
        {
            result.Should().BeEmpty();
            transactions.VerifyNoOtherCalls();
            config.VerifyNoOtherCalls();
            return;
        }
        query.Should().Be(new RefundCandidateQuery(userId, 40_000, At, d.Expected.GetProperty("windowDays").GetInt32(), accountId, providerId,
            CounterpartyKey.From(moneyIn.MerchantName), 3, moneyIn.Id == Guid.Empty ? null : moneyIn.Id));
        result.Should().Equal(candidates.Select(c => new RefundSuggestionDto(c.Original.Id, c.Original.AmountCents, c.RefundedCents, c.RemainingRefundableCents,
            "Shopee", food.Id, "Ăn uống", accountId, c.Original.TransactedAt)));
    }
}
