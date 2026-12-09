using FinMate.Backtest.Evaluation;
using FinMate.Backtest.Generation;
using FinMate.Backtest.Simulation;
using FinMate.Domain.Enums;
using FluentAssertions;

namespace FinMate.Tests.Unit.Backtest;

/// <summary>Phase 113, đặc tả 2.0 §6.1–6.5: K10–K14 chỉ đổi đúng phần chúng cài; ngoài phần đó, thế giới giống K0 từng giao dịch.</summary>
public class NewUserAndPayeeLessScenarioTests
{
    private static readonly int[] Seeds = [0, 7, 13];

    public static TheoryData<string, int> PersonaSeeds()
    {
        var data = new TheoryData<string, int>();
        foreach (var persona in GeneratorSpec.Personas)
        {
            foreach (var seed in Seeds)
            {
                data.Add(persona, seed);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(PersonaSeeds))]
    public void K10_WorldJ_StartsInMonthJ_AndIsK0CutAtThatDay(string persona, int seed)
    {
        var k0 = WorldBuilder.Build(persona, seed, ScenarioCodes.K0);
        for (var j = 0; j < ScenarioCodes.K10Worlds; j++)
        {
            var world = WorldBuilder.Build(persona, seed, ScenarioCodes.K10, variant: j);
            var month = new DateOnly(2025, 7, 1).AddMonths(j);

            world.Variant.Should().Be(j);
            world.FirstDay.Should().BeOnOrAfter(month).And.BeBefore(month.AddMonths(1));
            world.Transactions.Should().Equal(k0.Transactions.Where(t => t.Date >= world.FirstDay));
            world.Loans.Where(l => l.Start < world.FirstDay).Should().BeEmpty();
            world.Budgets.Should().Equal(k0.Budgets);
            world.SurveyZ.Should().Be(k0.SurveyZ);
            foreach (var a in world.Accounts)
            {
                a.OpeningBalanceCents.Should().Be(
                    k0.Accounts.Single(x => x.Id == a.Id).OpeningBalanceCents + BalanceEffects.Sum(k0.Transactions.Where(t => t.Date < world.FirstDay), a.Id));
            }
        }

        WorldBuilder.Build(persona, seed, ScenarioCodes.K10, variant: 3).FirstDay
            .Should().Be(WorldBuilder.Build(persona, seed, ScenarioCodes.K10, variant: 3).FirstDay);
    }

    [Fact]
    public void K10_IsScoredAtTheFixedAges_UpToTheEndOfTheEvaluationYear()
    {
        var early = WorldBuilder.Build(Persona.Student, 1, ScenarioCodes.K10, variant: 0);
        var late = WorldBuilder.Build(Persona.Student, 1, ScenarioCodes.K10, variant: 11);

        BacktestRunner.Origins(early, 45).Should().Equal(ScenarioCodes.K10Ages.Select(a => early.FirstDay.AddDays(a)));
        BacktestRunner.Origins(late, 1).Should().Equal(ScenarioCodes.K10Ages.Select(a => late.FirstDay.AddDays(a)).Where(d => d <= GeneratorSpec.EvaluationEnd))
            .And.Contain(late.FirstDay);
    }

    [Theory]
    [MemberData(nameof(PersonaSeeds))]
    public void K11_DropsOnlyThePayeeOfOneFixedBill(string persona, int seed)
    {
        var (k0, k11, diff) = Compare(persona, seed, ScenarioCodes.K11);
        var item = ScenarioPlans.KeylessFixedItem(persona);

        diff.Added.Should().BeEmpty();
        diff.Removed.Should().BeEmpty();
        diff.Changed.Should().NotBeEmpty();
        diff.Changed.Should().OnlyContain(c => c.Before.RecurringName == item);
        diff.Changed.Select(c => c.After).Should().Equal(diff.Changed.Select(c => c.Before with { Merchant = null }));
        k11.Transactions.Where(t => t.RecurringName == item).Should().OnlyContain(t => t.Merchant == null && t.CategorySlug == Slugs.Housing);
        k11.Recurring.Single(r => r.Name == item).Keyless.Should().BeTrue();
        k11.Recurring.Where(r => r.Name != item).Should().OnlyContain(r => !r.Keyless);
        k11.Recurring.Select(r => r with { Keyless = false }).Should().BeEquivalentTo(k0.Recurring, o => o.WithStrictOrdering());
        k11.PaymentLinks.Should().BeEmpty();
    }

    [Fact]
    public void K11_TheOracleItemHasNoPayee_AndKeepsTheDeclaredAmount()
    {
        var world = WorldBuilder.Build(Persona.Family, 2, ScenarioCodes.K11);
        var item = OracleRecurring.ItemsAt(world, GeneratorSpec.At(new DateOnly(2026, 3, 1), 0)).Single(i => i.Name == "Trả góp nhà");

        item.CounterpartyKey.Should().BeNull();
        item.CategoryId.Should().Be(GeneratorSpec.CategoryId(Slugs.Housing));
        item.AmountCents.Should().Be(world.Recurring.Single(r => r.Name == "Trả góp nhà").Occurrences[0].NominalCents);
    }

    [Theory]
    [MemberData(nameof(PersonaSeeds))]
    public void K12_IsK11WithPaymentLinks(string persona, int seed)
    {
        var k11 = WorldBuilder.Build(persona, seed, ScenarioCodes.K11);
        var k12 = WorldBuilder.Build(persona, seed, ScenarioCodes.K12);
        var item = ScenarioPlans.KeylessFixedItem(persona);

        k12.Transactions.Should().Equal(k11.Transactions);
        k12.Recurring.Should().BeEquivalentTo(k11.Recurring, o => o.WithStrictOrdering());
        k12.PaymentLinks.Should().Equal(PaymentLinks.Build(k11, GeneratorSpec.DefaultRootSeed));
        k12.PaymentLinks.Where(l => l.Manual).Should().NotBeEmpty().And.OnlyContain(l => l.ItemName == item);
        k12.PaymentLinks.Where(l => !l.Manual).Should().NotBeEmpty().And.OnlyContain(l => l.ItemName != item);
    }

    [Theory]
    [MemberData(nameof(PersonaSeeds))]
    public void K13_RaisesThePayeeLessBillBy25Percent_FromMonthM(string persona, int seed)
    {
        var k11 = WorldBuilder.Build(persona, seed, ScenarioCodes.K11);
        var k13 = WorldBuilder.Build(persona, seed, ScenarioCodes.K13);
        var item = ScenarioPlans.KeylessFixedItem(persona);
        var before = k11.Transactions.ToDictionary(t => t.Id);
        var changed = k13.Transactions.Where(t => before[t.Id] != t).ToList();

        k13.Transactions.Select(t => t.Id).Should().Equal(k11.Transactions.Select(t => t.Id));
        changed.Should().NotBeEmpty().And.OnlyContain(t => t.RecurringName == item && t.AmountCents == Rng.RoundTo(before[t.Id].AmountCents * 1.25, Rng.MoneyStep));
        var occurrences = k13.Recurring.Single(r => r.Name == item).Occurrences;
        changed.Select(t => t.Id).Should().BeSubsetOf(occurrences.Where(o => o.TransactionId is not null).Select(o => o.TransactionId!.Value));
        var from = changed.Min(t => occurrences.Single(o => o.TransactionId == t.Id).Due);
        from.Day.Should().Be(k13.Recurring.Single(r => r.Name == item).AnchorDay);
        from.Should().BeOnOrAfter(new DateOnly(2025, 8, 1)).And.BeBefore(new DateOnly(2026, 5, 1));
        k13.EventDays.Should().ContainSingle().Which.Should().Be(changed.Min(t => t.Date));

        var items = OracleRecurring.ItemsAt(k13, GeneratorSpec.At(new DateOnly(2026, 5, 15), 0));
        items.Select(i => i.Name).Should().Contain(item);
        var oracle = items.Single(i => i.Name == item);
        oracle.AmountCents.Should().Be(k13.Recurring.Single(r => r.Name == item).Occurrences[0].NominalCents, "khoản không ghi người nhận giữ số tiền khai");
    }

    [Theory]
    [MemberData(nameof(PersonaSeeds))]
    public void K14_AddsAPayeeLessParkingBill_AndExactAmountFlexiblePurchasesInItsWindow(string persona, int seed)
    {
        var (_, k14, diff) = Compare(persona, seed, ScenarioCodes.K14);
        var truth = k14.Recurring.Single(r => r.Name == ScenarioPlans.K14Item);
        var amount = truth.Occurrences[0].NominalCents;
        var bills = diff.Added.Where(t => t.RecurringName == ScenarioPlans.K14Item).ToList();
        var purchases = diff.Added.Where(t => t.RecurringName is null).ToList();

        diff.Removed.Should().BeEmpty();
        diff.Changed.Should().BeEmpty();
        truth.Keyless.Should().BeTrue();
        truth.Occurrences.Should().OnlyContain(o => o.NominalCents == amount);
        (amount % 10_000).Should().Be(0);
        amount.Should().BeInRange(100_000, 300_000);
        truth.AnchorDay.Should().BeInRange(1, 28);
        bills.Should().HaveCount(truth.Occurrences.Count(o => o.TransactionId is not null))
            .And.OnlyContain(t => t.Merchant == null && t.CategorySlug == Slugs.Transport && t.Type == TransactionType.Debit && t.AmountCents == amount);
        purchases.Should().OnlyContain(t => t.Merchant == "Gửi xe" && t.CategorySlug == Slugs.Transport && t.Label == TxLabel.Flexible && t.AmountCents == amount);
        foreach (var p in purchases)
        {
            var o = truth.Occurrences.Single(o => p.Id == CollisionId(k14, o.Due));
            p.Date.Should().BeOnOrAfter(o.Due.AddDays(-14)).And.BeOnOrBefore(o.Due.AddDays(7));
            p.At.ToOffset(TimeSpan.FromHours(7)).TimeOfDay.Should().BeGreaterThanOrEqualTo(TimeSpan.FromHours(7)).And.BeLessThanOrEqualTo(TimeSpan.FromHours(22));
        }

        k14.Recurring.Where(r => r.Name != ScenarioPlans.K14Item).Should().OnlyContain(r => !r.Keyless);
        k14.EventDays.Should().BeEmpty();
    }

    [Fact]
    public void K14_PurchasesCollideInAboutThirtyPercentOfMonths()
    {
        var months = 0;
        var hits = 0;
        foreach (var persona in GeneratorSpec.Personas)
        {
            foreach (var seed in Enumerable.Range(0, 10))
            {
                var world = WorldBuilder.Build(persona, seed, ScenarioCodes.K14);
                var dues = world.Recurring.Single(r => r.Name == ScenarioPlans.K14Item).Occurrences.Select(o => o.Due).ToList();
                var ids = world.Transactions.Select(t => t.Id).ToHashSet();
                months += dues.Count;
                hits += dues.Count(d => ids.Contains(CollisionId(world, d)));
            }
        }

        ((double)hits / months).Should().BeInRange(0.25, 0.35);
    }

    [Fact]
    public void ThePayeeLessScenarios_LeaveTheOtherScenariosUntouched()
    {
        foreach (var scenario in ScenarioCodes.Tier1)
        {
            var world = WorldBuilder.Build(Persona.Family, 4, scenario);
            world.Recurring.Should().OnlyContain(r => !r.Keyless);
            world.PaymentLinks.Should().BeEmpty();
            world.Variant.Should().Be(0);
        }
    }

    private static Guid CollisionId(SynthWorld world, DateOnly due)
        => GeneratorSpec.Id(world.UserId, $"k14:collide:{due.ToString("yyyy-MM", System.Globalization.CultureInfo.InvariantCulture)}");

    private static (SynthWorld K0, SynthWorld Other, Diff Diff) Compare(string persona, int seed, string scenario)
    {
        var k0 = WorldBuilder.Build(persona, seed, ScenarioCodes.K0);
        var other = WorldBuilder.Build(persona, seed, scenario);
        var before = k0.Transactions.ToDictionary(t => t.Id);
        var after = other.Transactions.ToDictionary(t => t.Id);
        var diff = new Diff(
            other.Transactions.Where(t => !before.ContainsKey(t.Id)).ToList(),
            k0.Transactions.Where(t => !after.ContainsKey(t.Id)).ToList(),
            k0.Transactions.Where(t => after.TryGetValue(t.Id, out var a) && a != t).Select(t => (t, after[t.Id])).ToList());
        return (k0, other, diff);
    }

    private sealed record Diff(
        IReadOnlyList<SynthTransaction> Added,
        IReadOnlyList<SynthTransaction> Removed,
        IReadOnlyList<(SynthTransaction Before, SynthTransaction After)> Changed);
}
