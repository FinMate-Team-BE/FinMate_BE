using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Agent;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.FinanceMethods;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Agent;

/// <summary>
/// Review độc lập PR #61 (P1-1): một câu hỏi có thể chạy cùng công cụ hai lần ("2 tỷ trong 3 năm, còn 3 tỷ trong 5 năm thì sao?"). Hai lần chạy dùng cùng id bằng chứng
/// (<c>alt_1_monthly</c>, <c>cut_horizon_monthly</c>, <c>alloc_1</c>...) và cùng khóa gói, nên bằng chứng lần hai bị bỏ (thẻ lần hai trỏ vào số của lần một) và hai kế hoạch
/// gộp thành một gói (hoặc không gói nào). Nay mỗi lần chạy có gói riêng và thẻ trỏ đúng số của lần chạy đó.
/// </summary>
public class AgentPlanRunsTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 10, 9, 0, 0, TimeSpan.FromHours(7));
    private static readonly long[] Income = [20_000_000, 20_000_000, 20_000_000, 20_000_000, 20_000_000, 20_000_000];
    private static readonly long[] Spend = [10_000_000, 10_000_000, 10_000_000, 10_000_000, 10_000_000, 10_000_000];

    private static JsonElement Args(object args) => JsonDocument.Parse(JsonSerializer.Serialize(args)).RootElement.Clone();

    /// <summary>Lần gọi lập kế hoạch thứ i trả <c>plans[i]</c> (hết danh sách thì lặp bản cuối).</summary>
    private sealed class FakeAi(IReadOnlyList<AgentPlanStep[]> plans) : IAgentAiClient
    {
        private int _calls;

        public Task<AgentGateResult> GateAsync(string text, CancellationToken ct = default) => Task.FromResult(new AgentGateResult(true, "finance_cue", null));

        public Task<AgentPlanResult> PlanAsync(AgentPlanRequest request, CancellationToken ct = default)
        {
            var steps = plans[Math.Min(_calls++, plans.Count - 1)];
            return Task.FromResult(new AgentPlanResult(steps[0].Tool, steps, null, null));
        }

        public Task<AgentComposeResult> ComposeAsync(string question, IReadOnlyList<Evidence> evidence, bool skipVerifier = false, CancellationToken ct = default)
            => Task.FromResult(new AgentComposeResult([new AgentClaim("Đây là hai kế hoạch.", [evidence[0].Id])], false, false, null));

        public Task<IReadOnlyList<AgentMemoryEntry>> GetMemoryAsync(Guid userId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<AgentMemoryEntry>>([]);

        public Task PutMemoryAsync(Guid userId, string key, string value, CancellationToken ct = default) => Task.CompletedTask;

        public Task<int> DeleteMemoryAsync(Guid userId, string? key, CancellationToken ct = default) => Task.FromResult(0);
    }

    private sealed class NoCache : ICacheService
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => Task.FromResult<T?>(default);

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) => Task.CompletedTask;

        public Task RemoveAsync(string key, CancellationToken ct = default) => Task.CompletedTask;

        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => Task.FromResult(true);

        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => Task.FromResult<string?>(null);
    }

    private static readonly CategorySpendVnd[] TwoCategories =
        [new CategorySpendVnd("food", "Ăn uống", 9_000_000), new CategorySpendVnd("shopping", "Mua sắm", 3_000_000)];

    private static Task<AgentAnswerDto> AskAsync(params AgentPlanStep[] steps) => AskPlansAsync(TwoCategories, null, steps);

    private static Task<AgentAnswerDto> AskPlansAsync(IReadOnlyList<CategorySpendVnd> categories, IAgentTool? extraTool, params AgentPlanStep[][] plans)
    {
        var source = new InMemoryFinancialDataSource(Income, Spend, 0, null, categories);
        var goals = new Mock<ISavingGoalRepository>();
        goals.Setup(g => g.GetListForUserAsync(It.IsAny<Guid>(), SavingGoalStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        var preliminary = new PreliminaryCapacityService(Mock.Of<IUserRepository>(), Mock.Of<IUserMethodService>(), Mock.Of<ISurveyRepository>(), config.Object);
        IAgentTool[] tools = [new GoalPlanTool(source, goals.Object, preliminary, config.Object), new PlanBudgetTool(source, config.Object)];
        var registry = new ToolRegistry(extraTool is null ? tools : [.. tools, extraTool]);
        var orchestrator = new AgentOrchestrator(
            new FakeAi(plans), new ToolExecutor(registry), new IncomeHistory(source), new ConversationStore(new NoCache()), new AgentTraceContext(), () => Now,
            config: config.Object);
        return orchestrator.AskAsync(Guid.NewGuid(), "kế hoạch giúp mình");
    }

    private static AgentEvidenceDto Cited(AgentAnswerDto answer, SuggestedActionDto action, string prefix)
        => answer.Evidence.Single(e => action.EvidenceIds.Contains(e.Id) && e.Id.StartsWith(prefix, StringComparison.Ordinal));

    [Fact]
    public async Task TwoGoalPlans_AreTwoBundles_EachOneGoalAndOneLimit_WhoseNumbersAreTheirOwn()
    {
        var answer = await AskAsync(
            new AgentPlanStep("goal_plan", Args(new { target_vnd = 2_000_000_000L, months = 36 })),
            new AgentPlanStep("goal_plan", Args(new { target_vnd = 3_000_000_000L, months = 60 })));

        answer.Bundles.Should().HaveCount(2, "mỗi lần chạy là một kế hoạch riêng");
        var today = VietnamTime.DateOf(Now);
        foreach (var (bundle, target) in answer.Bundles!.Zip(new[] { 2_000_000_000L, 3_000_000_000L }))
        {
            var members = bundle.ActionIndexes.Select(i => answer.SuggestedActions[i]).ToList();
            members.Select(a => a.Kind).Should().BeEquivalentTo([SuggestedActionKinds.CreateGoal, SuggestedActionKinds.SetBudgetLimit]);
            var goal = members.Single(a => a.Kind == SuggestedActionKinds.CreateGoal);
            var limit = members.Single(a => a.Kind == SuggestedActionKinds.SetBudgetLimit);
            goal.AmountVnd.Should().Be(target);

            var months = (DateOnly.Parse(goal.Date!).Year - today.Year) * 12 + DateOnly.Parse(goal.Date!).Month - today.Month;
            var monthly = (target + months - 1) / months;
            Cited(answer, goal, "alt_").ValueVnd.Should().Be(monthly, "nút tạo mục tiêu trỏ vào số góp mỗi tháng của chính mục tiêu này");
            Cited(answer, limit, "cut_horizon_monthly").ValueVnd.Should().Be(monthly, "nút hạn mức trỏ vào số góp của kế hoạch cùng gói");
            Cited(answer, limit, "cut_limit").ValueVnd.Should().Be(limit.AmountVnd);
        }

        answer.SuggestedActions.SelectMany(a => a.EvidenceIds).Should().OnlyContain(id => answer.Evidence.Any(e => e.Id == id), "mọi nút đều có bằng chứng được gửi");
    }

    [Fact]
    public async Task TwoBudgetPlans_AreTwoBundles_AndEachLimitPointsToItsOwnAllocation()
    {
        var answer = await AskAsync(
            new AgentPlanStep("plan_budget", Args(new { save_vnd = 2_000_000, income_vnd = 20_000_000 })),
            new AgentPlanStep("plan_budget", Args(new { save_vnd = 5_000_000, income_vnd = 20_000_000 })));

        answer.Bundles.Should().HaveCount(2);
        answer.Bundles!.Select(b => b.ActionIndexes.Count).Should().Equal(2, 2);
        answer.Bundles!.SelectMany(b => b.ActionIndexes).Should().OnlyHaveUniqueItems();
        foreach (var action in answer.SuggestedActions)
        {
            Cited(answer, action, "alloc_").ValueVnd.Should().Be(action.AmountVnd, "số trên nút khớp bằng chứng nó trích");
        }

        answer.Bundles!.Select(b => b.ActionIndexes.Sum(i => answer.SuggestedActions[i].AmountVnd!.Value)).Should().Equal(18_000_000, 15_000_000);
    }

    [Fact]
    public async Task TheSameFactFromTwoRuns_IsSentOnce()
    {
        var answer = await AskAsync(
            new AgentPlanStep("plan_budget", Args(new { save_vnd = 2_000_000, income_vnd = 20_000_000 })),
            new AgentPlanStep("plan_budget", Args(new { save_vnd = 5_000_000, income_vnd = 20_000_000 })));

        answer.Evidence.Count(e => e.Key == "income").Should().Be(1, "thu nhập giống hệt ở hai lần chạy là một bằng chứng");
        answer.Evidence.Count(e => e.Key == "save").Should().Be(2, "số tiết kiệm khác nhau là hai bằng chứng");
    }

    private static readonly JsonElement GoalA = Args(new { target_vnd = 2_000_000_000L, months = 36 });
    private static readonly JsonElement GoalAReordered = JsonDocument.Parse("""{"months":36,"target_vnd":2000000000}""").RootElement.Clone();
    private static readonly JsonElement BadGoal = Args(new { target_vnd = 2_000_000_000L, months = 0 });   // months < 1: bị từ chối, buộc lập kế hoạch lại

    private static void NoDuplicateButtons(AgentAnswerDto answer)
        => answer.SuggestedActions.Select(a => (a.Kind, a.Date, a.AmountVnd, a.CategorySlug)).Should().OnlyHaveUniqueItems("không có nút trùng chiếm chỗ");

    /// <summary>Lượt cuối review PR #61 (N1): lập kế hoạch lại sau một bước bị từ chối thường lặp lại bước đã chạy được. Cùng công cụ và cùng tham số thì không là lần chạy mới.</summary>
    [Fact]
    public async Task AReplanRepeatingAGoalPlanWithTheSameArguments_IsOneBundle_WithoutDuplicateButtons()
    {
        var answer = await AskPlansAsync(TwoCategories, null,
            [new AgentPlanStep("goal_plan", GoalA), new AgentPlanStep("goal_plan", BadGoal)],
            [new AgentPlanStep("goal_plan", GoalAReordered)]);

        answer.Bundles.Should().ContainSingle();
        NoDuplicateButtons(answer);
        answer.Evidence.Should().NotContain(e => e.Id.Contains('~'), "không có lần chạy thứ hai");
    }

    [Fact]
    public async Task AReplanRepeatingABudgetPlanOfSixGroups_KeepsAllSixButtons_AndNoDuplicatesInTheCap()
    {
        CategorySpendVnd[] six =
        [
            new("food", "Ăn uống", 9_000_000), new("shopping", "Mua sắm", 6_000_000), new("transport", "Di chuyển", 5_000_000),
            new("bills", "Hóa đơn", 4_000_000), new("health", "Sức khỏe", 3_000_000), new("entertainment", "Giải trí", 2_000_000),
        ];
        var budget = new AgentPlanStep("plan_budget", Args(new { save_vnd = 2_000_000, income_vnd = 20_000_000 }));

        var answer = await AskPlansAsync(six, null, [budget, new AgentPlanStep("goal_plan", BadGoal)], [budget]);

        answer.SuggestedActions.Should().HaveCount(6);
        NoDuplicateButtons(answer);
        answer.Bundles.Should().ContainSingle().Which.ActionIndexes.Should().HaveCount(6);
    }

    /// <summary>
    /// Lượt cuối review PR #61 (N2): một lần chạy trả hai bằng chứng cùng id mà khác số. Trước đây bản sau bị đổi tên và MỌI thẻ của lần chạy bị trỏ sang bản sau.
    /// Nay giữ bản đầu (như main) và thẻ trỏ vào nó.
    /// </summary>
    [Fact]
    public async Task ARunReturningTheSameIdTwice_KeepsTheFirst_AndItsCardPointsToIt()
    {
        var answer = await AskPlansAsync(TwoCategories, new DuplicateIdTool(), [new AgentPlanStep("dup_ids", Args(new { }))]);

        answer.Evidence.Should().ContainSingle(e => e.Id.StartsWith("limit", StringComparison.Ordinal)).Which.ValueVnd.Should().Be(1_000_000);
        answer.SuggestedActions.Should().ContainSingle().Which.EvidenceIds.Should().Equal("limit");
    }

    private sealed class DuplicateIdTool : IAgentTool
    {
        public ToolSpec Spec { get; } = new("dup_ids", "Trả hai bằng chứng cùng id.", []);

        public Task<ToolResult> RunAsync(ToolContext context, JsonElement args, CancellationToken ct = default)
            => Task.FromResult(ToolResult.Ok(
                [Money("limit", 1_000_000), Money("limit", 2_000_000)],
                [new SuggestedActionDto(SuggestedActionKinds.SetBudgetLimit, "Đặt hạn mức", 1_000_000, null, "food", "Ăn uống", ["limit"])]));

        private static Evidence Money(string id, long value) => new(id, id, value, "Hạn mức", "VND", EvidenceSource.Estimated, Now, 0.9);
    }
}
