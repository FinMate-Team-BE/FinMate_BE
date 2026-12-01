using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, G16: hai <c>PUT /transactions/{id}/related</c> cùng lúc cho CÙNG một khoản tiền vào với hai khoản gốc khác nhau. Trước đây chỉ
/// khoản gốc bị khoá nên cả hai lượt qua chốt và cả hai khoản gốc bị đánh dấu đảo. Giờ dòng khoản tiền vào cũng bị khoá: đúng một khoản gốc bị đảo.
/// </summary>
[Collection("Integration")]
public class RelatedLinkRaceTests : IClassFixture<AuthApiFactory>
{
    private readonly RefundApi _api;

    public RelatedLinkRaceTests(AuthApiFactory factory)
    {
        _api = new RefundApi(factory);
    }

    [Fact]
    public async Task OneCreditLinkedToTwoOriginalsAtOnce_ReversesExactlyOne()
    {
        for (var round = 0; round < 5; round++)
        {
            var s = await _api.StartAsync();
            var a = await _api.SpendAsync(s, 100_000);
            var b = await _api.SpendAsync(s, 100_000);
            var credit = await _api.EarnAsync(s, 100_000);

            await Task.WhenAll(_api.LinkAsync(s, credit.Id, a.Id, "Reversal"), _api.LinkAsync(s, credit.Id, b.Id, "Reversal"));

            var reversed = await _api.WithDbAsync(db => db.Transactions.Where(t => (t.Id == a.Id || t.Id == b.Id) && t.IsReversed).Select(t => t.Id).ToListAsync());
            reversed.Should().ContainSingle($"lượt {round}: một khoản tiền vào chỉ đảo được một khoản gốc");
            (await _api.GetAsync(s, credit.Id)).RelatedTransactionId.Should().Be(reversed.Single());
        }
    }
}
