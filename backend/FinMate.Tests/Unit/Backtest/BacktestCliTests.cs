using FinMate.Application.Forecasting;
using FinMate.Backtest;
using FinMate.Backtest.Generation;
using FluentAssertions;

namespace FinMate.Tests.Unit.Backtest;

/// <summary>Phase 113 (đặc tả 2.0 §12): chọn mô hình và kịch bản từ dòng lệnh.</summary>
public class BacktestCliTests
{
    [Theory]
    [InlineData("v3", ForecastMethods.MeanDowIncomeSumBand)]
    [InlineData("v6", ForecastMethods.MeanDowIncomeSumBandSurveyLinked)]
    [InlineData(ForecastMethods.MeanDowIncomeSumBandSurveyLinked, ForecastMethods.MeanDowIncomeSumBandSurveyLinked)]
    public void Method_SelectsTheForecastMethod(string arg, string expected)
        => Program.Parse(["--method", arg]).Options.Settings.Method.Should().Be(expected);

    [Fact]
    public void WithoutMethod_TheRunStaysOnTheDefault_V3()
        => Program.Parse([]).Options.Settings.Method.Should().Be(ForecastMethods.Default).And.Be(ForecastMethods.MeanDowIncomeSumBand);

    [Theory]
    [InlineData("v4")]
    [InlineData(ForecastMethods.MedianBand)]
    public void Method_RejectsAnythingAnAdminCannotSelect(string arg)
        => FluentActions.Invoking(() => Program.Parse(["--method", arg])).Should().Throw<ArgumentException>();

    [Fact]
    public void Scenarios_TakesAListOfCodes_InTheGivenOrder()
        => Program.Parse(["--scenarios", "K6,K0"]).Options.Scenarios.Should().Equal(ScenarioCodes.K6, ScenarioCodes.K0);

    [Fact]
    public void Scenarios_DefaultsToTier1_AndTier1IsAnAlias()
    {
        Program.Parse([]).Options.Scenarios.Should().Equal(ScenarioCodes.Tier1);
        Program.Parse(["--scenarios", "tier1"]).Options.Scenarios.Should().Equal(ScenarioCodes.Tier1);
    }

    [Fact]
    public void SurveyOptions_DefaultToTheBaseCase_AndCanBeOverridden()
    {
        Program.Parse([]).Options.Survey.Should().Be(SurveyOptions.Base).And.Be(new SurveyOptions(-0.10, 0.30, 1.0));
        Program.Parse(["--survey-bias", "-0.25", "--survey-sigma", "0.5", "--survey-map-factor", "1.2"]).Options.Survey
            .Should().Be(new SurveyOptions(-0.25, 0.5, 1.2));
        FluentActions.Invoking(() => Program.Parse(["--survey-sigma", "-1"])).Should().Throw<ArgumentException>();
        FluentActions.Invoking(() => Program.Parse(["--survey-bias", "x"])).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void ManualLinkP_DefaultsToAHalf_AndMustBeAProbability()
    {
        Program.Parse([]).Options.ManualLinkP.Should().Be(0.5);
        Program.Parse(["--manual-link-p", "0"]).Options.ManualLinkP.Should().Be(0);
        FluentActions.Invoking(() => Program.Parse(["--manual-link-p", "1.5"])).Should().Throw<ArgumentException>();
    }

    [Theory]
    [InlineData("K0,K99")]
    [InlineData("")]
    [InlineData("K0,K0")]
    public void Scenarios_RejectsUnknownEmptyOrRepeatedCodes(string arg)
        => FluentActions.Invoking(() => Program.Parse(["--scenarios", arg])).Should().Throw<ArgumentException>();
}
