using System.Net;
using System.Text.Json;
using FinMate.Application.Common;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review PR #62, P1-1, phía backend: thông báo VCB chỉ có ND. ai-service lại ra tên từ ND như main (<c>ND CONG TY ABC TRA LUONG THANG</c> →
/// "CONG TY ABC TRA LUONG THANG", ghim ở <c>ai-service/tests/unit/test_corpus_counterparty.py</c>). AI giả trả đúng tên đó: lần trả khớp khoản định kỳ
/// có từ trước (khóa đối tác dựng từ tên cũ), nên không vào chi sinh hoạt và <c>/me/spendable</c> không trừ hai lần.
/// </summary>
[Collection("Integration")]
public class NotificationRecurringCounterpartyTests : IClassFixture<RefundApiFactory>
{
    private const string Salary = "CONG TY ABC TRA LUONG THANG";
    private const string Water = "SAWACO NUOC SACH";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly BankBalanceApi _api;

    public NotificationRecurringCounterpartyTests(RefundApiFactory factory)
    {
        _api = new BankBalanceApi(factory);
    }

    private async Task<TransferApi.Wallets> UserWithSalaryAndWaterBillAsync()
    {
        var w = await _api.StartAsync(vcb: 50_000_000);
        var today = VietnamTime.DateOf(DateTimeOffset.UtcNow);
        await _api.Base.WithDbAsync(async db =>
        {
            await db.Users.Where(u => u.Id == w.UserId).ExecuteUpdateAsync(s => s.SetProperty(u => u.MonthlyIncomeCents, 20_000_000L));
            var now = DateTimeOffset.UtcNow;
            db.RecurringItems.AddRange(
                Item(w.UserId, RecurringDirection.Inflow, Salary, 20_000_000, today, now),
                Item(w.UserId, RecurringDirection.Outflow, Water, 500_000, today, now));
            await db.SaveChangesAsync();
            return 0;
        });
        var declared = await _api.Base.SendAsync(HttpMethod.Put, "/api/v1/me/cost-declarations", w.S.Token,
            new { confirmed = new[] { "debt", "fixed", "irregular", "saving" }, savingAmountCents = 0 });
        declared.StatusCode.Should().Be(HttpStatusCode.OK);
        return w;
    }

    private static RecurringItem Item(Guid userId, RecurringDirection direction, string name, long amount, DateOnly due, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(), UserId = userId, Direction = direction, Name = name, CounterpartyKey = CounterpartyKey.From(name), AmountCents = amount,
        Cadence = RecurringCadence.Monthly, NextDueDate = due, AnchorDay = due.Day, Status = RecurringStatus.Active, CreatedAt = now, UpdatedAt = now,
    };

    private async Task<JsonElement> SpendableAsync(TransferApi.Wallets w)
    {
        var response = await _api.Base.SendAsync(HttpMethod.Get, "/api/v1/me/spendable", w.S.Token);
        response.StatusCode.Should().Be(HttpStatusCode.OK);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("data");
    }

    private async Task PayAsync(TransferApi.Wallets w, long amount, string type, string? merchant, string nd)
    {
        var at = DateTimeOffset.UtcNow;
        var draft = await _api.NotifyAsync(w, amount, at, at, null, type, BankBalanceApi.Vcb, category: "bills", merchant: merchant, description: nd);
        await _api.ConfirmAsync(w, draft);
    }

    [Fact]
    public async Task VcbSalaryAndBillNamedFromTheNote_MatchTheirRecurringItems_AndSpendableIsNotTakenTwice()
    {
        var w = await UserWithSalaryAndWaterBillAsync();
        var before = await SpendableAsync(w);

        await PayAsync(w, 20_000_000, "credit", Salary, Salary);
        await PayAsync(w, 500_000, "debit", Water, Water);
        var after = await SpendableAsync(w);

        var safe = after.GetProperty("safeSpend");
        (safe.GetProperty("livingSpentCents").GetInt64() + safe.GetProperty("livingSpentTodayCents").GetInt64()).Should().Be(0, "hóa đơn nước đã nằm trong C");
        after.GetProperty("spendableCents").GetInt64().Should().Be(before.GetProperty("spendableCents").GetInt64());
        after.GetProperty("incomeCents").GetInt64().Should().Be(20_000_000);

        var keys = await _api.Base.WithDbAsync(db => db.Transactions.Where(t => t.UserId == w.UserId && t.MerchantName != null)
            .Select(t => t.MerchantName!).ToListAsync());
        keys.Select(CounterpartyKey.From).Should().BeEquivalentTo([CounterpartyKey.From(Salary), CounterpartyKey.From(Water)],
            "khóa đối tác của lần trả bằng khóa của khoản định kỳ cũ");
    }

    // Đặc tả lỗi P1-1 (PR #62 trước khi sửa ai-service): ND không ra tên thì lần trả không khớp khoản định kỳ và bị trừ hai lần.
    [Fact]
    public async Task WithoutTheName_TheBillIsCountedAsLivingSpendAndTakenTwice()
    {
        var w = await UserWithSalaryAndWaterBillAsync();
        var before = await SpendableAsync(w);

        await PayAsync(w, 500_000, "debit", null, Water);
        var after = await SpendableAsync(w);

        after.GetProperty("safeSpend").GetProperty("livingSpentTodayCents").GetInt64().Should().Be(500_000);
        after.GetProperty("spendableCents").GetInt64().Should().Be(before.GetProperty("spendableCents").GetInt64() - 500_000);
    }
}
