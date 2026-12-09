using FinMate.Application.FinanceMethods;
using FinMate.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.FinanceMethods;

/// <summary>
/// Kế hoạch tháng từ khảo sát (đặc tả 2026-11-23-onboarding-financial-plan-design.md §6): code tính, không LLM. Số ví dụ: thu 10 triệu, chia 50/30/20.
/// </summary>
public class FinancialPlanCalculatorTests
{
    private const long Income = 10_000_000;

    private static readonly PlanGroup[] FiftyThirtyTwenty =
    [
        new("needs_pct", "Nhu cầu", AllocationKinds.Spend, ["housing", "bills", "food", "transport", "health", "family"], 50),
        new("wants_pct", "Mong muốn", AllocationKinds.Spend, ["shopping", "entertainment", "education"], 30),
        new("goals_pct", "Mục tiêu", AllocationKinds.Save, [], 20),
    ];

    private static PlanInput Input(
        long income,
        Dictionary<string, long> fixedByCategory,
        Dictionary<string, long> declared,
        IReadOnlyList<PlanGroup> groups,
        long fixedOther = 0)
        => new(income, fixedByCategory, fixedOther, declared, groups);

    private static PlanCategoryLine Line(FinancialPlan plan, string slug) => plan.Categories.Single(c => c.Slug == slug);

    private static PlanInput UnderTheCapInput(long food = 1_500_000) => Input(
        Income,
        new() { ["housing"] = 2_500_000, ["bills"] = 500_000 },
        new() { ["food"] = food, ["transport"] = 500_000, ["shopping"] = 1_000_000 },
        FiftyThirtyTwenty);

    // Mục tiêu tiết kiệm (Flow 3): cảnh báo khi tổng tiền cần để dành mỗi tháng lớn hơn phần dư của kế hoạch.
    [Fact]
    public void NoGoals_NoGoalsWarning()
    {
        var plan = FinancialPlanCalculator.Calculate(UnderTheCapInput());

        plan.Warnings.Should().NotContain("goals_exceed_surplus");
    }

    [Fact]
    public void GoalsExactlyEqualToSurplus_NoGoalsWarning()
    {
        var surplus = FinancialPlanCalculator.Calculate(UnderTheCapInput()).SurplusVnd;

        var plan = FinancialPlanCalculator.Calculate(UnderTheCapInput() with { GoalsPerMonthVnd = surplus });

        plan.Warnings.Should().NotContain("goals_exceed_surplus");
    }

    [Fact]
    public void GoalsAboveSurplus_AddsGoalsWarning_WithoutChangingTheNumbers()
    {
        var baseline = FinancialPlanCalculator.Calculate(UnderTheCapInput());

        var plan = FinancialPlanCalculator.Calculate(UnderTheCapInput() with { GoalsPerMonthVnd = baseline.SurplusVnd + 1 });

        plan.Warnings.Should().Contain("goals_exceed_surplus");
        plan.SurplusVnd.Should().Be(baseline.SurplusVnd);
        plan.PlannedSpendVnd.Should().Be(baseline.PlannedSpendVnd);
    }

    [Fact]
    public void Deficit_KeepsOnlyTheDeficitWarning_EvenWithGoals()
    {
        var plan = FinancialPlanCalculator.Calculate(
            Input(Income, new() { ["housing"] = 12_000_000 }, new(), FiftyThirtyTwenty) with { GoalsPerMonthVnd = 1_000_000 });

        plan.Warnings.Should().Contain("deficit").And.NotContain("goals_exceed_surplus");
    }

    // Lỗi thật 04/12/2026: khảo sát rút gọn không còn câu chi theo nhóm, người dùng không khai gì thì kế hoạch trống ("Hạn mức từng khoản" không có dòng nào).
    [Fact]
    public void NothingDeclared_SuggestsLimitsFromTheMethodsGroupCaps()
    {
        var plan = FinancialPlanCalculator.Calculate(Input(Income, new(), new(), FiftyThirtyTwenty));

        // nhóm nhu cầu: 50% = 5.000.000 chia đều 6 khoản, làm tròn xuống nghìn; nhóm mong muốn: 30% = 3.000.000 chia 3 khoản
        plan.Categories.Should().HaveCount(9);
        plan.Categories.Where(c => c.GroupKey == "needs_pct").Should().OnlyContain(c => c.LimitVnd == 833_000 && c.Suggested);
        plan.Categories.Where(c => c.GroupKey == "wants_pct").Should().OnlyContain(c => c.LimitVnd == 1_000_000 && c.Suggested);
        plan.Categories.Should().OnlyContain(c => c.FixedVnd == 0 && c.DeclaredVnd == 0 && c.ReducedByVnd == 0);
        plan.PlannedSpendVnd.Should().Be(7_998_000);
        plan.SurplusVnd.Should().Be(2_002_000, "phần để dành 20% còn nguyên");
        plan.Warnings.Should().BeEmpty();
    }

    // Người dùng đã khai khoản cố định ở "Các khoản phải trừ" nhưng chưa khai chi linh hoạt: cố định giữ nguyên, phần trần còn lại chia cho các khoản chưa có số.
    [Fact]
    public void FixedCostsOnly_KeepTheFixed_AndShareTheRoomLeftInTheGroupCap()
    {
        var plan = FinancialPlanCalculator.Calculate(Input(
            Income, new() { ["housing"] = 2_500_000, ["bills"] = 500_000 }, new(), FiftyThirtyTwenty));

        // nhu cầu: trần 5.000.000, cố định 3.000.000, còn 2.000.000 chia 4 khoản chưa có số (ăn uống, đi lại, sức khỏe, gia đình)
        Line(plan, "housing").Should().Match<PlanCategoryLine>(l => l.LimitVnd == 2_500_000 && l.FixedVnd == 2_500_000 && !l.Suggested);
        Line(plan, "bills").LimitVnd.Should().Be(500_000);
        plan.Categories.Where(c => c.GroupKey == "needs_pct" && c.Suggested).Should().HaveCount(4).And.OnlyContain(c => c.LimitVnd == 500_000);
        plan.Categories.Where(c => c.GroupKey == "wants_pct").Should().HaveCount(3).And.OnlyContain(c => c.Suggested && c.LimitVnd == 1_000_000);
        plan.FixedVnd.Should().Be(3_000_000);
        plan.PlannedSpendVnd.Should().Be(8_000_000);
        plan.SurplusVnd.Should().Be(2_000_000);
        plan.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void FixedCostsAboveTheGroupCap_WarnAndSuggestNothingForThatGroup()
    {
        var plan = FinancialPlanCalculator.Calculate(Input(Income, new() { ["housing"] = 6_000_000 }, new(), FiftyThirtyTwenty));

        plan.Categories.Where(c => c.GroupKey == "needs_pct").Select(c => c.Slug).Should().Equal("housing");
        plan.Warnings.Should().Contain(FinancialPlanCalculator.WarningFixedExceedsGroupPrefix + "needs_pct");
        plan.Categories.Where(c => c.GroupKey == "wants_pct").Should().OnlyContain(c => c.Suggested);
    }

    [Fact]
    public void DeclaringEvenOneThing_MeansNoSuggestionsAtAll()
    {
        // chỉ khai ăn uống: giữ đúng số khai, không thêm số gợi ý cho nhóm hay danh mục họ không nói tới
        var plan = FinancialPlanCalculator.Calculate(Input(Income, new(), new() { ["food"] = 1_500_000 }, FiftyThirtyTwenty));

        plan.Categories.Select(c => c.Slug).Should().Equal("food");
        Line(plan, "food").Suggested.Should().BeFalse();
        plan.PlannedSpendVnd.Should().Be(1_500_000);
    }

    [Fact]
    public void GroupsWithoutACapOrWithoutCategories_SuggestNothing()
    {
        PlanGroup[] groups =
        [
            new(null, "Phần còn lại", AllocationKinds.Spend, ["food"], null),
            new("needs_pct", "Nhu cầu", AllocationKinds.Spend, [], 50),
            new("goals_pct", "Mục tiêu", AllocationKinds.Save, ["shopping"], 20),
        ];

        FinancialPlanCalculator.Calculate(Input(Income, new(), new(), groups)).Categories.Should().BeEmpty();
    }

    // 04/12/2026: phương pháp không có tỉ lệ trần (Dòng tiền, Phong bì...) làm kế hoạch trống; chia phần còn lại theo trọng số (chi tiêu thật hoặc mẫu admin).
    [Fact]
    public void AGroupWithoutACap_SharesWhatIsLeftByTheWeights_AndStretchesWithIncome()
    {
        PlanGroup[] groups = [new(null, "Chi tiêu", AllocationKinds.Spend, ["food", "transport", "shopping"], null), new("saving_pct", "Tiết kiệm", AllocationKinds.Save, [], 20)];
        var weights = new Dictionary<string, long> { ["food"] = 50, ["transport"] = 30, ["shopping"] = 20 };

        var plan = FinancialPlanCalculator.Calculate(new PlanInput(10_000_000, new Dictionary<string, long> { ["housing"] = 2_000_000 }, 0, new Dictionary<string, long>(), groups, weights));

        // còn lại = 10tr − 2tr cố định − 2tr để dành = 6tr
        plan.Categories.Where(l => l.Suggested).ToDictionary(l => l.Slug, l => l.LimitVnd)
            .Should().BeEquivalentTo(new Dictionary<string, long> { ["food"] = 3_000_000, ["transport"] = 1_800_000, ["shopping"] = 1_200_000 });

        var richer = FinancialPlanCalculator.Calculate(new PlanInput(20_000_000, new Dictionary<string, long> { ["housing"] = 2_000_000 }, 0, new Dictionary<string, long>(), groups, weights));
        richer.Categories.Single(l => l.Slug == "food").LimitVnd.Should().BeGreaterThan(3_000_000, "thu nhập tăng thì phần chia tăng theo");
    }

    [Fact]
    public void AGroupWithoutACap_WithNoWeights_SuggestsNothing()
    {
        PlanGroup[] groups = [new(null, "Chi tiêu", AllocationKinds.Spend, ["food"], null)];

        FinancialPlanCalculator.Calculate(new PlanInput(10_000_000, new Dictionary<string, long>(), 0, new Dictionary<string, long>(), groups, null)).Categories.Should().BeEmpty();
    }

    [Fact]
    public void UnderTheCap_KeepsWhatTheUserDeclared()
    {
        var plan = FinancialPlanCalculator.Calculate(UnderTheCapInput());

        plan.Categories.Should().OnlyContain(c => c.LimitVnd == c.DeclaredVnd && c.ReducedByVnd == 0);
        Line(plan, "housing").LimitVnd.Should().Be(2_500_000);
        Line(plan, "food").GroupKey.Should().Be("needs_pct");
        plan.FixedVnd.Should().Be(3_000_000);
        plan.PlannedSpendVnd.Should().Be(6_000_000);
        plan.SurplusVnd.Should().Be(4_000_000);
        plan.SaveTargetVnd.Should().Be(2_000_000);
        plan.Warnings.Should().BeEmpty();
        AssertTotals(plan);
    }

    [Fact]
    public void OverTheCap_ShrinksOnlyFlexibleSpendingInThatGroup()
    {
        var plan = FinancialPlanCalculator.Calculate(UnderTheCapInput(food: 2_500_000));

        Line(plan, "food").LimitVnd.Should().Be(1_666_000);
        Line(plan, "food").ReducedByVnd.Should().Be(834_000);
        Line(plan, "transport").LimitVnd.Should().Be(333_000);
        Line(plan, "transport").ReducedByVnd.Should().Be(167_000);
        Line(plan, "housing").LimitVnd.Should().Be(2_500_000);
        Line(plan, "shopping").LimitVnd.Should().Be(1_000_000);
        plan.SurplusVnd.Should().Be(4_001_000);
        plan.Warnings.Should().BeEmpty();
        AssertTotals(plan);
    }

    [Fact]
    public void FixedCostsAboveTheCap_ZeroFlexibleAndWarn()
    {
        var plan = FinancialPlanCalculator.Calculate(Input(
            Income,
            new() { ["housing"] = 6_000_000 },
            new() { ["food"] = 1_500_000, ["transport"] = 500_000 },
            FiftyThirtyTwenty));

        Line(plan, "food").LimitVnd.Should().Be(0);
        Line(plan, "transport").LimitVnd.Should().Be(0);
        Line(plan, "housing").LimitVnd.Should().Be(6_000_000, "khoản cố định không bao giờ bị co");
        plan.Warnings.Should().Contain("fixed_exceeds_group:needs_pct");
    }

    [Fact]
    public void SpendingAboveIncome_StillReturnsAPlanFlaggedDeficit()
    {
        var plan = FinancialPlanCalculator.Calculate(Input(
            5_000_000,
            new() { ["housing"] = 3_000_000 },
            new(),
            [],
            fixedOther: 3_000_000));

        plan.SurplusVnd.Should().Be(-1_000_000);
        plan.FixedVnd.Should().Be(6_000_000);
        plan.Warnings.Should().Contain("deficit").And.NotContain("below_save_target");
    }

    [Fact]
    public void DeclaringMoreThanTheIncome_ShrinksCappedGroups_AndKeepsUncappedOnes()
    {
        // Ba danh mục khai ≥ 30% mỗi cái: nhóm có trần bị co, nhóm "phần còn lại" giữ nguyên nên vẫn có thể thâm hụt.
        PlanGroup[] groups =
        [
            new("living_pct", "Sinh hoạt", AllocationKinds.Spend, ["food", "shopping"], 70),
            new(null, "Còn lại", AllocationKinds.Spend, ["entertainment"], null),
        ];
        var plan = FinancialPlanCalculator.Calculate(Input(
            Income, new(), new() { ["food"] = 4_000_000, ["shopping"] = 4_000_000, ["entertainment"] = 4_000_000 }, groups));

        (Line(plan, "food").LimitVnd + Line(plan, "shopping").LimitVnd).Should().BeLessThanOrEqualTo(7_000_000);
        Line(plan, "entertainment").LimitVnd.Should().Be(4_000_000);
        plan.SurplusVnd.Should().BeNegative();
        plan.Warnings.Should().Contain("deficit");
    }

    [Fact]
    public void AnEmptyAllocation_KeepsDeclaredSpending()
    {
        var plan = FinancialPlanCalculator.Calculate(Input(Income, new() { ["housing"] = 2_000_000 }, new() { ["food"] = 3_000_000 }, []));

        Line(plan, "food").LimitVnd.Should().Be(3_000_000);
        Line(plan, "food").GroupKey.Should().BeNull();
        plan.SurplusVnd.Should().Be(5_000_000);
        plan.SaveTargetVnd.Should().Be(0);
        plan.Warnings.Should().BeEmpty();
    }

    [Fact]
    public void SurplusBelowTheSaveTarget_Warns()
    {
        PlanGroup[] groups =
        [
            new(null, "Chi tiêu", AllocationKinds.Spend, ["food", "shopping"], null),
            new("saving_pct", "Tiết kiệm", AllocationKinds.Save, [], 20),
        ];
        var plan = FinancialPlanCalculator.Calculate(Input(Income, new(), new() { ["food"] = 6_000_000, ["shopping"] = 3_000_000 }, groups));

        plan.SurplusVnd.Should().Be(1_000_000);
        plan.SaveTargetVnd.Should().Be(2_000_000);
        plan.Warnings.Should().Equal("below_save_target");
    }

    [Fact]
    public void Categories_AreSortedByLimitDescending_ThenBySlug()
    {
        var plan = FinancialPlanCalculator.Calculate(Input(
            Income, new(), new() { ["transport"] = 500_000, ["food"] = 1_000_000, ["bills"] = 500_000 }, FiftyThirtyTwenty));

        plan.Categories.Select(c => c.Slug).Should().Equal("food", "bills", "transport");
    }

    [Theory]
    [InlineData(9_999_999)]
    public void TotalsAlwaysAddUpToIncome(long food)
    {
        var plan = FinancialPlanCalculator.Calculate(UnderTheCapInput(food));

        AssertTotals(plan);
    }

    private static void AssertTotals(FinancialPlan plan)
    {
        (plan.PlannedSpendVnd + plan.SurplusVnd).Should().Be(plan.IncomeVnd);
        plan.Categories.Sum(c => c.LimitVnd).Should().Be(plan.PlannedSpendVnd);
        plan.Categories.Should().OnlyContain(c => c.LimitVnd % 1_000 == 0);
    }
}
