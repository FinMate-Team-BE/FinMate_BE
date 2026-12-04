using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Forecasting;
using FinMate.Domain.Enums;

namespace FinMate.Application.Agent;

/// <summary>
/// Thẻ "Tạo quỹ khẩn cấp" của <c>runway</c> và <c>stress_test</c>: số dư đủ sống ít hơn <see cref="AgentSettings.EmergencyFundMonths"/> tháng (theo chi tiêu tháng cao Q90)
/// và người dùng chưa có mục tiêu đang hoạt động cùng tên thì gợi ý mục tiêu bằng chừng ấy tháng chi tiêu cao. Số tiền có bằng chứng <c>emergency_target</c>; app tạo khi người dùng bấm.
/// </summary>
public static class EmergencyFund
{
    public const string EvidenceId = "emergency_target";

    public static async Task AddAsync(
        GoalInputs inputs, ToolContext context, ISavingGoalRepository goals, AgentSettings settings, List<Evidence> evidence, List<SuggestedActionDto> actions, CancellationToken ct)
    {
        var months = settings.EmergencyFundMonths;
        if (months <= 0 || inputs.SpendQ90 <= 0 || Resilience.RunwayMonths(inputs.Balance, inputs.SpendQ90) >= months)
        {
            return;
        }

        var texts = settings.Texts;
        var name = AgentTexts.Render(texts, "emergency_goal_name").Trim();
        var active = await goals.GetListForUserAsync(context.UserId, SavingGoalStatus.Active, ct);
        if (active.Any(g => string.Equals(g.Name.Trim(), name, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        var amount = CeilToThousand(months * inputs.SpendQ90);
        var horizon = settings.EmergencyFundHorizonMonths;
        evidence.Add(inputs.Money(EvidenceId, EvidenceId, amount, EvidenceSource.Estimated, context.Now, AgentTexts.Render(texts, "emergency_target", ("months", months))));
        actions.Add(new SuggestedActionDto(
            SuggestedActionKinds.CreateGoal,
            AgentTexts.Render(texts, "action_emergency_goal", ("amount", LocalTemplateComposer.FormatVnd(amount)), ("duration", AgentTexts.Render(texts, "duration_months", ("months", horizon)))),
            amount, VietnamTime.DateOf(context.Now).AddMonths(horizon).ToString("yyyy-MM-dd"), null, null, [EvidenceId], Name: name));
    }

    private static long CeilToThousand(long value) => (value + 999) / 1_000 * 1_000;
}
