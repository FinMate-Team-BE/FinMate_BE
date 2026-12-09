using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions.Transfers;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Transactions;

public class BalancePreviewReportTests(ITestOutputHelper output)
{
    private static readonly Guid Wallet = Guid.Parse("33333333-3333-3333-3333-333333333333");
    private static readonly Guid Cash = Guid.Parse("44444444-4444-4444-4444-444444444444");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function203", typeof(BalancePreviewReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ChangesAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Mock<IFinancialAccountRepository> accounts = new();
        accounts.Setup(a => a.GetByIdAsync(Wallet, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new FinancialAccount { Id = Wallet, UserId = userId, AccountName = "Ví MoMo", BalanceCents = 500_000 });
        accounts.Setup(a => a.GetByIdAsync(Cash, userId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("cashOwned") ? new FinancialAccount { Id = Cash, UserId = userId, AccountName = "Tiền mặt", BalanceCents = 0 } : null);
        Dictionary<Guid, long> deltas = new()
        {
            [Wallet] = d.Input.GetProperty("walletDelta").GetInt64(),
            [Cash] = d.Input.GetProperty("cashDelta").GetInt64(),
        };
        IReadOnlyList<BalanceChangeDto> changes = await BalancePreview.ChangesAsync(accounts.Object, userId, deltas, CancellationToken.None);
        List<BalanceChangeDto> expected = [];
        if (deltas[Wallet] != 0) expected.Add(new BalanceChangeDto(Wallet, "Ví MoMo", 500_000, 500_000 + deltas[Wallet]));
        if (deltas[Cash] != 0 && d.InputBool("cashOwned")) expected.Add(new BalanceChangeDto(Cash, "Tiền mặt", 0, deltas[Cash]));
        changes.Should().Equal(expected);
        changes.Count.Should().Be(d.Expected.GetProperty("changes").GetInt32());
        accounts.Verify(a => a.GetByIdAsync(Wallet, userId, It.IsAny<CancellationToken>()), deltas[Wallet] != 0 ? Times.Once() : Times.Never());
        accounts.Verify(a => a.GetByIdAsync(Cash, userId, It.IsAny<CancellationToken>()), deltas[Cash] != 0 ? Times.Once() : Times.Never());
    }
}
