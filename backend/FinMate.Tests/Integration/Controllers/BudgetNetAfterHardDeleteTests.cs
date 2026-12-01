using System.Net;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Greptile PR #55 (G10 tiếp): xoá cứng một thành viên tính lại kỳ ngân sách nhóm. Trước đây phép tính lại chặn ở 0 và bỏ chi ròng (null), nên khoản
/// hoàn 200.000 còn lại của người ở lại bị quên: khoản chi 100.000 tiếp theo hiện 100.000 thay vì max(0, 100.000 − 200.000) = 0.
/// </summary>
[Collection("Integration")]
public class BudgetNetAfterHardDeleteTests : IClassFixture<AuthApiFactory>, IAsyncLifetime
{
    private readonly AuthApiFactory _factory;
    private readonly GroupFundApi _api;

    public BudgetNetAfterHardDeleteTests(AuthApiFactory factory)
    {
        _factory = factory;
        _api = new GroupFundApi(factory);
    }

    public Task InitializeAsync() => _factory.SetGroupsEnabledAsync(true);

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record BudgetData(Guid Id, long SpentCents);

    private static DateTimeOffset LastMonth()
        => new(VietnamTime.Today().AddDays(1 - VietnamTime.Today().Day).AddDays(-5).ToDateTime(new TimeOnly(12, 0)), TimeSpan.FromHours(7));

    private Task<GroupFundApi.IdData> ShareAsync(GroupFundApi.User user, Guid groupId, Guid category, long amount, DateTimeOffset at)
        => _api.ReadAsync<GroupFundApi.IdData>(HttpMethod.Post, "/api/v1/transactions", user.Token, new
        {
            financialAccountId = user.AccountId, categoryId = category, amountCents = amount, transactionType = "Debit", transactedAt = at, groupId,
        });

    private async Task<long> SpentAsync(GroupFundApi.User viewer, Guid groupId, Guid budgetId)
        => (await _api.ReadAsync<List<BudgetData>>(HttpMethod.Get, $"/api/v1/groups/{groupId}/budgets", viewer.Token)).Single(x => x.Id == budgetId).SpentCents;

    [Fact]
    public async Task AfterAMembersHardDelete_TheRemainingRefundIsStillRemembered()
    {
        var (owner, groupId) = await _api.NewGroupAsync();
        var b = await _api.JoinAsync(owner, groupId, name: "B");
        var bills = await _api.SystemCategoryAsync(owner.Token, "bills");
        var budget = await _api.ReadAsync<BudgetData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/budgets", owner.Token, new { categoryId = bills, limitCents = 1_000_000L });

        var lastMonth = await ShareAsync(owner, groupId, bills, 200_000, LastMonth());
        (await _api.SendAsync(HttpMethod.Post, $"/api/v1/transactions/{lastMonth.Id}/refunds", owner.Token, new { amountCents = 200_000, transactedAt = DateTimeOffset.UtcNow }))
            .StatusCode.Should().Be(HttpStatusCode.Created);
        await ShareAsync(b, groupId, bills, 50_000, DateTimeOffset.UtcNow);
        (await SpentAsync(owner, groupId, budget.Id)).Should().Be(0, "max(0, 50.000 − 200.000)");

        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<IUserHardDeleter>().HardDeleteAsync(b.Id);
        }

        (await SpentAsync(owner, groupId, budget.Id)).Should().Be(0);
        await ShareAsync(owner, groupId, bills, 100_000, DateTimeOffset.UtcNow);
        (await SpentAsync(owner, groupId, budget.Id)).Should().Be(0, "max(0, 100.000 − 200.000): khoản hoàn còn lại vẫn được nhớ");
    }

    [Fact]
    public async Task AGroupBudgetCreatedAfterACrossMonthRefund_StartsFromTheNet()
    {
        var (owner, groupId) = await _api.NewGroupAsync();
        var bills = await _api.SystemCategoryAsync(owner.Token, "bills");
        var lastMonth = await ShareAsync(owner, groupId, bills, 200_000, LastMonth());
        (await _api.SendAsync(HttpMethod.Post, $"/api/v1/transactions/{lastMonth.Id}/refunds", owner.Token, new { amountCents = 200_000, transactedAt = DateTimeOffset.UtcNow }))
            .StatusCode.Should().Be(HttpStatusCode.Created);

        var budget = await _api.ReadAsync<BudgetData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/budgets", owner.Token, new { categoryId = bills, limitCents = 1_000_000L });
        await ShareAsync(owner, groupId, bills, 100_000, DateTimeOffset.UtcNow);

        (await SpentAsync(owner, groupId, budget.Id)).Should().Be(0, "ngân sách tạo giữa tháng bắt đầu từ chi ròng −200.000");
    }
}
