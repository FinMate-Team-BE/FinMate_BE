namespace FinMate.Application.Agent;

/// <summary>
/// Gộp kết quả của một lần chạy công cụ (một bước kế hoạch) vào câu trả lời. Một câu có thể chạy cùng công cụ hai lần ("2 tỷ trong 3 năm, còn 3 tỷ trong 5 năm?"),
/// và hai lần chạy dùng cùng id bằng chứng và cùng khóa gói (review PR #61, P1-1). Quy tắc:
/// <list type="bullet">
/// <item>Bằng chứng khử trùng theo (lần chạy, id): cùng id mà nội dung giống hệt (cùng khóa, số, chữ, đơn vị) là một sự thật, giữ một bản; nội dung khác thì bản của lần
/// chạy sau đổi id thành <c>{id}~{lần chạy}</c> và mọi thẻ của lần chạy đó trỏ theo id mới, nên thẻ luôn trỏ đúng số của chính nó.</item>
/// <item>Thẻ có gói mang số lần chạy (<see cref="SuggestedActionDto.BundleRun"/>), nên <see cref="AgentBundles"/> tách gói theo (khóa, lần chạy).</item>
/// </list>
/// </summary>
public static class AgentRuns
{
    public static void Merge(int run, IReadOnlyList<Evidence> runEvidence, IReadOnlyList<SuggestedActionDto>? runActions, List<Evidence> evidence, List<SuggestedActionDto> actions)
    {
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var item in runEvidence)
        {
            var existing = evidence.FirstOrDefault(e => e.Id == item.Id);
            if (existing is null)
            {
                evidence.Add(item);
                continue;
            }

            if (SameFact(existing, item) || renamed.ContainsKey(item.Id))
            {
                continue; // một lần chạy trả cùng id hai lần: giữ bản đầu như trước
            }

            var suffix = $"~{run}";
            var id = item.Id[..Math.Min(item.Id.Length, EvidenceKey.MaxLength - suffix.Length)] + suffix;
            renamed[item.Id] = id;
            if (evidence.All(e => e.Id != id))
            {
                evidence.Add(item with { Id = id });
            }
        }

        foreach (var action in runActions ?? [])
        {
            var ids = renamed.Count == 0 ? action.EvidenceIds : action.EvidenceIds.Select(id => renamed.GetValueOrDefault(id, id)).ToList();
            actions.Add(action with { EvidenceIds = ids, BundleRun = action.BundleKey is null ? 0 : run });
        }
    }

    private static bool SameFact(Evidence a, Evidence b)
        => a.Key == b.Key && a.ValueVnd == b.ValueVnd && a.Text == b.Text && a.Unit == b.Unit && a.Source == b.Source;
}
