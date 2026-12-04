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

    private sealed class FakeAi(params AgentPlanStep[] steps) : IAgentAiClient
    {
        public Task<AgentGateResult> GateAsync(string text, CancellationToken ct = default) => Task.FromResult(new AgentGateResult(true, "finance_cue", null));

        public Task<AgentPlanResult> PlanAsync(AgentPlanRequest request, CancellationToken ct = default)
            => Task.FromResult(new AgentPlanResult(steps[0].Tool, steps, null, null));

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

    private static Task<AgentAnswerDto> AskAsync(params AgentPlanStep[] steps)
    {
        var source = new InMemoryFinancialDataSource(Income, Spend, 0, null,
            [new CategorySpendVnd("food", "Ăn uống", 9_000_000), new CategorySpendVnd("shopping", "Mua sắm", 3_000_000)]);
        var goals = new Mock<ISavingGoalRepository>();
        goals.Setup(g => g.GetListForUserAsync(It.IsAny<Guid>(), SavingGoalStatus.Active, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        var preliminary = new PreliminaryCapacityService(Mock.Of<IUserRepository>(), Mock.Of<IUserMethodService>(), Mock.Of<ISurveyRepository>(), config.Object);
        var registry = new ToolRegistry([new GoalPlanTool(source, goals.Object, preliminary, config.Object), new PlanBudgetTool(source, config.Object)]);
        var orchestrator = new AgentOrchestrator(
            new FakeAi(steps), new ToolExecutor(registry), new IncomeHistory(source), new ConversationStore(new NoCache()), new AgentTraceContext(), () => Now,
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
}
