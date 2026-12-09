using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Forecasting;
using FinMate.Backtest.Generation;
using FinMate.Backtest.Simulation;
using FluentAssertions;

namespace FinMate.Tests.Unit.Backtest;

/// <summary>Phase 113 (đặc tả 2.0 §10): khảo sát giả — chi thật T, sai số khai, đáp án, bảng quy đổi, và v6 đọc nó qua <c>ISurveyRepository</c>.</summary>
public class SurveyModelTests
{
    private static readonly SurveyOptions Exact = new(0, 0, 1);

    [Theory]
    [InlineData(4_999_000, "A")]
    [InlineData(5_000_000, "B")]
    [InlineData(14_999_000, "C")]
    [InlineData(24_999_000, "D")]
    [InlineData(25_000_000, "E")]
    public void Answer_PicksTheSurveyBin(long truth, string expected)
        => SurveyModel.Answer(truth, 0.0, Exact).Should().Be(expected);

    [Fact]
    public void Answer_AppliesTheBiasAndTheNoise()
    {
        SurveyModel.Answer(5_400_000, 0.0, SurveyOptions.Base).Should().Be("A", "5,4tr × e^−0,10 ≈ 4,89tr");
        SurveyModel.Answer(5_400_000, 1.0, SurveyOptions.Base).Should().Be("B", "5,4tr × e^0,20 ≈ 6,6tr");
        SurveyModel.Answer(5_400_000, 5.0, SurveyOptions.Base with { Sigma = 0 }).Should().Be("A", "σ = 0 bỏ qua Z");
    }

    [Fact]
    public void Estimate_IsTheOwnersTable_ScaledAndRoundedToAThousand()
    {
        SurveyModel.Estimate(SurveyOptions.Base).Should().BeEquivalentTo(new Dictionary<string, long>
        {
            ["avg_monthly_spend:A"] = 3_500_000, ["avg_monthly_spend:B"] = 7_500_000, ["avg_monthly_spend:C"] = 12_500_000,
            ["avg_monthly_spend:D"] = 20_000_000, ["avg_monthly_spend:E"] = 30_000_000,
        });
        SurveyModel.Estimate(SurveyOptions.Base with { MapFactor = 0.8 })["avg_monthly_spend:A"].Should().Be(2_800_000);
        SurveyModel.Estimate(SurveyOptions.Base with { MapFactor = 1.2 })["avg_monthly_spend:E"].Should().Be(36_000_000);
    }

    [Theory]
    [InlineData(Persona.StableWorker, new[] { "Tiền nhà", "Điện lực", "Nước sạch", "Internet", "Cước di động" })]
    [InlineData(Persona.Family, new[] { "Trả góp nhà", "Học phí con", "Điện lực", "Nước sạch", "Internet" })]
    [InlineData(Persona.SmallTrader, new[] { "Thuê sạp", "Điện lực", "Cước di động" })]
    public void Truth_IsNominalFlexibleSpendPlusTheFixedBillsOfTheStartMonth_WithoutTransfersFundsOrStock(string persona, string[] bills)
    {
        var world = WorldBuilder.Build(persona, 3, ScenarioCodes.K0);
        var profile = WorldBuilder.ProfileOf(persona, 3);
        var fixedCosts = bills.Sum(b => world.Recurring.Single(r => r.Name == b).Occurrences.First(o => o.Due.Month == 1 && o.Due.Year == 2025).NominalCents);

        world.SurveyTruthMonthlyCents.Should().Be(Rng.RoundTo(profile.FlexMonthlyCents + fixedCosts, Rng.MoneyStep));
    }

    [Fact]
    public void Truth_OfANewUser_UsesTheDriftAndBillsOfTheirStartMonth()
    {
        var world = WorldBuilder.Build(Persona.Student, 2, ScenarioCodes.K6);
        var profile = WorldBuilder.ProfileOf(Persona.Student, 2);
        var start = world.FirstDay;
        var k = ((start.Year - 2025) * 12) + start.Month - 1;
        var fixedCosts = new[] { "Phòng trọ", "Cước di động" }
            .Sum(b => world.Recurring.Single(r => r.Name == b).Occurrences.First(o => o.Due.Year == start.Year && o.Due.Month == start.Month).NominalCents);

        world.SurveyTruthMonthlyCents.Should().Be(Rng.RoundTo((profile.FlexMonthlyCents * Math.Pow(1 + profile.MonthlyDrift, k)) + fixedCosts, Rng.MoneyStep));
    }

    [Fact]
    public void Z_BelongsToThePerson_SoEveryScenarioGetsTheSameDraw()
    {
        var z = WorldBuilder.Build(Persona.Freelancer, 5, ScenarioCodes.K0).SurveyZ;

        z.Should().NotBe(0);
        WorldBuilder.Build(Persona.Freelancer, 5, ScenarioCodes.K6).SurveyZ.Should().Be(z);
        WorldBuilder.Build(Persona.Freelancer, 6, ScenarioCodes.K0).SurveyZ.Should().NotBe(z);
    }

    [Fact]
    public void V6_UsesTheSurveyForAShortHistoryWithoutBudgets_AndV3DoesNot()
    {
        var v3 = new ForecastSettings();
        var v6 = v3 with { Method = ForecastMethods.MeanDowIncomeSumBandSurveyLinked };
        var hits = 0;
        foreach (var seed in Enumerable.Range(0, 20))
        {
            var world = WorldBuilder.Build(Persona.StableWorker, seed, ScenarioCodes.K6);
            if (world.Budgets.Count > 0)
            {
                continue;
            }

            var origin = world.FirstDay.AddDays(14);
            new ForecastHarness(world, v3).ForecastAt(origin, 30).Basis.Should().Be("average");
            if (new ForecastHarness(world, v6).ForecastAt(origin, 30).Basis == "survey")
            {
                hits++;
            }
        }

        hits.Should().BeGreaterThan(0, "mức khảo sát trừ chi cố định còn dương với ít nhất một người không đặt ngân sách");
    }

    [Fact]
    public void V3_IgnoresTheSurvey_WhateverItsParameters()
    {
        var world = WorldBuilder.Build(Persona.Student, 0, ScenarioCodes.K6);
        var origin = world.FirstDay.AddDays(14);

        Json(new ForecastHarness(world, new ForecastSettings(), 0, new SurveyOptions(-1, 2, 3)).ForecastAt(origin, 30))
            .Should().Be(Json(new ForecastHarness(world, new ForecastSettings()).ForecastAt(origin, 30)));
    }

    [Fact]
    public void WithFullHistory_V6EqualsV3ToTheDong()
    {
        var world = WorldBuilder.Build(Persona.Family, 1, ScenarioCodes.K0);
        var origin = new DateOnly(2025, 10, 7);
        var v3 = new ForecastHarness(world, new ForecastSettings()).ForecastAt(origin, 30);
        var v6 = new ForecastHarness(world, new ForecastSettings { Method = ForecastMethods.MeanDowIncomeSumBandSurveyLinked }).ForecastAt(origin, 30);

        Json(v6 with { Method = null }).Should().Be(Json(v3 with { Method = null }));
    }

    private static string Json(CashflowForecastDto forecast) => JsonSerializer.Serialize(forecast);
}
