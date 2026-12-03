using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Vị từ "số ngân hàng đã gồm" (<c>FinancialAccount.Covers</c>) phân biệt vế nguồn và vế đích bằng package, dựa trên bất biến: mỗi user có tối đa một
/// ví SỐNG cho mỗi package (<c>uq_financial_accounts_user_package</c>). Test này giữ bất biến đó ở mức DB, kể cả khi code bị vượt qua.
/// </summary>
[Collection("Integration")]
public class WalletPackageUniquenessTests : IClassFixture<RefundApiFactory>
{
    private readonly BankBalanceApi _api;

    public WalletPackageUniquenessTests(RefundApiFactory factory)
    {
        _api = new BankBalanceApi(factory);
    }

    [Fact]
    public async Task ASecondLiveWalletWithTheSamePackage_IsRefusedByTheDatabase()
    {
        var w = await _api.StartAsync();

        var insert = () => _api.Base.WithDbAsync(async db =>
        {
            db.FinancialAccounts.Add(new FinancialAccount
            {
                Id = Guid.NewGuid(), UserId = w.UserId, AccountType = AccountType.Bank, AccountName = "VCB 2", PackageName = BankBalanceApi.Vcb,
                CreatedAt = DateTimeOffset.UtcNow, UpdatedAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync();
        });

        (await insert.Should().ThrowAsync<DbUpdateException>()).Which.InnerException!.Message.Should().Contain("uq_financial_accounts_user_package");
    }
}
