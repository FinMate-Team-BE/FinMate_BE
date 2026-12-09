using FinMate.Backtest.Generation;
using FinMate.Backtest.Simulation;
using FinMate.Domain.Enums;
using FluentAssertions;

namespace FinMate.Tests.Unit.Backtest;

/// <summary>Phase 113 (đặc tả 2.0 §11): liên kết trả giả và cách <see cref="WorldView"/> đưa nó vào <c>PaidRecurringItemId</c>.</summary>
public class PaymentLinksTests
{
    private const ulong Root = GeneratorSpec.DefaultRootSeed;

    [Fact]
    public void KeyedItems_GetAMatchedLink_ForEveryPaidDebitOrCredit_AtTheTransactionTime()
    {
        var world = WorldBuilder.Build(Persona.Family, 1, ScenarioCodes.K0);
        var links = PaymentLinks.Build(world, Root);
        var byId = world.Transactions.ToDictionary(t => t.Id);
        var expected = world.Recurring
            .Where(r => !r.Volatile && r.Cadence is RecurringCadence.Monthly or RecurringCadence.Weekly)
            .SelectMany(r => r.Occurrences.Where(o => o.TransactionId is { } id && byId.TryGetValue(id, out var t) && t.Type != TransactionType.Transfer)
                .Select(o => (o.TransactionId!.Value, r.Name)))
            .ToList();

        links.Should().HaveCount(expected.Count).And.OnlyContain(l => !l.Manual && l.Draw == 0 && l.CreatedAt == byId[l.TransactionId].At);
        links.Select(l => (l.TransactionId, l.ItemName)).Should().BeEquivalentTo(expected);
        links.Should().Contain(l => byId[l.TransactionId].Type == TransactionType.Credit, "khoản thu định kỳ cũng được tracker liên kết");
        links.Should().NotContain(l => l.ItemName == "Đại lý" || l.ItemName == "Gửi tiết kiệm" || l.ItemName == "Quỹ gia đình");
    }

    [Fact]
    public void KeylessItems_AreMarkedByHand_WithALagOfZeroToThreeDays_AndTheDrawIsDeterministic()
    {
        var world = Keyless(WorldBuilder.Build(Persona.Family, 1, ScenarioCodes.K0), "Internet");
        var byId = world.Transactions.ToDictionary(t => t.Id);
        var manual = PaymentLinks.Build(world, Root).Where(l => l.ItemName == "Internet").ToList();

        manual.Should().NotBeEmpty().And.OnlyContain(l => l.Manual && l.Draw >= 0 && l.Draw < 1);
        manual.Select(l => (l.CreatedAt - byId[l.TransactionId].At).TotalDays).Should().OnlyContain(d => d == 0 || d == 1 || d == 2 || d == 3)
            .And.Contain(d => d > 0);
        PaymentLinks.Build(world, Root).Should().Equal(PaymentLinks.Build(world, Root));
        PaymentLinks.Build(world, Root + 1).Where(l => l.Manual).Select(l => l.Draw).Should().NotEqual(manual.Select(l => l.Draw));
    }

    [Fact]
    public void Effective_KeepsEveryMatchedLink_AndTheManualOnesBelowP()
    {
        var world = Keyless(WorldBuilder.Build(Persona.Family, 1, ScenarioCodes.K0), "Internet");
        var links = PaymentLinks.Build(world, Root);
        var manual = links.Count(l => l.Manual);

        PaymentLinks.Effective(links, 0).Should().OnlyContain(l => !l.Manual).And.HaveCount(links.Count - manual);
        PaymentLinks.Effective(links, 1).Should().HaveCount(links.Count);
        PaymentLinks.Effective(links, 0.5).Should().OnlyContain(l => !l.Manual || l.Draw < 0.5);
    }

    [Fact]
    public void WorldView_FillsPaidRecurringItemId_OnlyOnceTheLinkExists()
    {
        var plain = WorldBuilder.Build(Persona.Family, 1, ScenarioCodes.K0);
        var world = Keyless(plain, "Internet");
        world = world with { PaymentLinks = PaymentLinks.Build(world, Root) };
        var late = world.PaymentLinks.First(l => l.Manual && l.CreatedAt.Date > world.Transactions.Single(t => t.Id == l.TransactionId).At.Date
            && l.Due >= GeneratorSpec.EvaluationStart);
        var clock = new BacktestClock();
        var view = new WorldView(world, clock);
        clock.SetOrigin(DateOnly.FromDateTime(late.CreatedAt.ToOffset(TimeSpan.FromHours(7)).Date));
        var row = view.Raw(GeneratorSpec.DataStart, GeneratorSpec.DataEnd).Single(t => t.Id == late.TransactionId);
        row.PaidRecurringItemId.Should().BeNull("người dùng chưa đánh dấu");

        clock.Now = late.CreatedAt.AddMinutes(1);
        view.Raw(GeneratorSpec.DataStart, GeneratorSpec.DataEnd).Single(t => t.Id == late.TransactionId).PaidRecurringItemId
            .Should().Be(OracleRecurring.ItemId(world.UserId, "Internet"));

        var withoutLinks = new WorldView(plain, clock).Raw(GeneratorSpec.DataStart, GeneratorSpec.DataEnd);
        withoutLinks.Should().OnlyContain(t => t.PaidRecurringItemId == null);
    }

    internal static SynthWorld Keyless(SynthWorld world, string name)
        => world with { Recurring = world.Recurring.Select(r => r.Name == name ? r with { Keyless = true } : r).ToList() };
}
