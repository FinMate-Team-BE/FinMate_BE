using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions.Transfers;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class TransferSuggestionsReportTests(ITestOutputHelper output)
{
    private static readonly Guid Vcb = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Momo = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function204", typeof(TransferSuggestionsReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ForAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        DateTimeOffset at = DateTimeOffset.UtcNow.AddMinutes(-d.Input.GetProperty("createdMinutesAgo").GetInt32());
        TransactionStatus status = Enum.Parse<TransactionStatus>(d.InputString("status"));
        TransactionType debitType = Enum.Parse<TransactionType>(d.InputString("debitType"));
        bool hinted = d.InputBool("hinted");
        Transaction debit = new() { Id = Guid.NewGuid(), UserId = userId, FinancialAccountId = Vcb, AmountCents = 500_000, TransactionType = debitType, Status = status, TransactedAt = at, CreatedAt = at };
        Transaction credit = new() { Id = Guid.NewGuid(), UserId = userId, FinancialAccountId = Momo, AmountCents = 500_000, TransactionType = TransactionType.Credit, Status = status, TransactedAt = at.AddMinutes(1), CreatedAt = at.AddMinutes(1) };
        List<Transaction> input = d.Input.GetProperty("transactions").GetInt32() == 0 ? [] : [debit, credit];
        Mock<ITransactionRepository> transactions = new();
        transactions.Setup(t => t.ListTransferProbesAsync(It.Is<TransferProbeQuery>(q => q.UserId == userId), It.IsAny<CancellationToken>()))
            .ReturnsAsync([Probe(debit, hinted), Probe(credit, hinted)]);
        Mock<IFinancialAccountRepository> accounts = new();
        accounts.Setup(a => a.GetListByUserAsync(userId, It.IsAny<CancellationToken>())).ReturnsAsync(new List<FinancialAccount>
        {
            new() { Id = Vcb, UserId = userId, AccountName = "VCB của tôi", AccountType = AccountType.Bank, ProviderConfig = new ProviderConfig { ProviderKey = "vietcombank", DisplayName = "Vietcombank" } },
            new() { Id = Momo, UserId = userId, AccountName = "Ví MoMo", AccountType = AccountType.EWallet, ProviderConfig = new ProviderConfig { ProviderKey = "momo", DisplayName = "MoMo" } },
        });
        Mock<ISystemConfigProvider> config = new();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(0, new SystemConfigDocument(), null));
        TransferSuggestions service = new(transactions.Object, accounts.Object, config.Object);
        IReadOnlyDictionary<Guid, TransferSuggestionDto> result = await service.ForAsync(userId, input);
        int expected = d.Expected.GetProperty("suggestions").GetInt32();
        result.Should().HaveCount(expected);
        if (expected == 2)
        {
            result[debit.Id].Should().BeEquivalentTo(new TransferSuggestionDto(nameof(TransferKind.WalletTopup),
                new TransferPairedDto(credit.Id, 500_000, credit.TransactedAt, Momo, "Ví MoMo"), [], 0));
            result[credit.Id].PairedTransaction!.Id.Should().Be(debit.Id);
        }
        if (expected == 1)
        {
            result[credit.Id].Should().BeEquivalentTo(new TransferSuggestionDto(nameof(TransferKind.WalletTopup), null,
                [new TransferAccountDto(Vcb, "VCB của tôi", nameof(AccountType.Bank))], null));
        }
        bool queried = d.Expected.GetProperty("probesQueried").GetBoolean();
        transactions.Verify(t => t.ListTransferProbesAsync(It.IsAny<TransferProbeQuery>(), It.IsAny<CancellationToken>()), queried ? Times.Once() : Times.Never());
    }

    private static TransferProbe Probe(Transaction t, bool hinted) => new(t.Id, t.TransactionType, t.Status, t.AmountCents, t.TransactedAt, t.CreatedAt, t.FinancialAccountId,
        null, null, hinted ? NotificationRelationHint.Transfer : null, hinted ? TransferKind.WalletTopup : null);
}
