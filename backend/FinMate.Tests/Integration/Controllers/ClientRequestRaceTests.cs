using System.Net;
using FinMate.API.Controllers;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, TP3: hàng đợi offline gửi lại cùng <c>clientRequestId</c> gần như cùng lúc. Lần thua vi phạm unique index; trước đây trả 500,
/// giờ thử lại và trả về giao dịch của lần thắng. Tiền chỉ đổi một lần.
/// </summary>
[Collection("Integration")]
public class ClientRequestRaceTests : IClassFixture<RefundApiFactory>
{
    private readonly RefundApi _api;

    public ClientRequestRaceTests(RefundApiFactory factory)
    {
        _api = new RefundApi(factory);
    }

    [Fact]
    public async Task ConcurrentManualEntries_WithOneClientRequestId_AllSucceed_AndChargeOnce()
    {
        var s = await _api.StartAsync();
        var requestId = Guid.NewGuid();
        var request = new CreateManualTransactionRequest(s.Account, s.Shopping, 100_000, TransactionType.Debit, DateTimeOffset.UtcNow, "Cà phê", null, requestId);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _api.SendAsync(HttpMethod.Post, "/api/v1/transactions", s.Token, request)));

        responses.Select(r => r.StatusCode).Should().OnlyContain(c => c == HttpStatusCode.Created || c == HttpStatusCode.OK);
        (await _api.WithDbAsync(db => db.Transactions.CountAsync(t => t.ClientRequestId == requestId))).Should().Be(1);
        (await _api.BalanceAsync(s.Account)).Should().Be(5_000_000 - 100_000);
    }

    [Fact]
    public async Task ConcurrentTransfers_WithOneClientRequestId_AllSucceed_AndMoveOnce()
    {
        var s = await _api.StartAsync();
        var savings = await _api.CreateAccountAsync(s.Token, "Tiết kiệm", 0);
        var request = new CreateTransferRequest(s.Account, savings, 300_000, DateTimeOffset.UtcNow, null, Guid.NewGuid());

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _api.SendAsync(HttpMethod.Post, "/api/v1/transactions/transfer", s.Token, request)));

        responses.Select(r => r.StatusCode).Should().OnlyContain(c => c == HttpStatusCode.Created || c == HttpStatusCode.OK);
        (await _api.BalanceAsync(savings)).Should().Be(300_000);
    }
}
