namespace FinMate.Application.Agent;

/// <summary>
/// Gom các thẻ cùng <see cref="SuggestedActionDto.BundleKey"/> và cùng lần chạy (<see cref="SuggestedActionDto.BundleRun"/>, xem <see cref="AgentRuns"/>) thành một kế hoạch bấm một lần. Chỉ gửi gói khi MỌI thẻ của nó còn trong danh sách đã gửi
/// (sau khi bỏ trùng và cắt bớt) và gói có ít nhất hai thẻ; thiếu một thẻ thì gói làm dở nên không gửi, các nút lẻ vẫn bấm được. Tên gói là mẫu <c>bundle_{khóa}</c>.
/// </summary>
public static class AgentBundles
{
    public static IReadOnlyList<AgentBundleDto> Build(IReadOnlyList<SuggestedActionDto> shown, IReadOnlyList<SuggestedActionDto> all, IReadOnlyDictionary<string, string>? texts)
        => shown.Select((action, index) => (Group: (action.BundleKey, action.BundleRun), Index: index))
            .Where(x => x.Group.BundleKey is not null)
            .GroupBy(x => x.Group)
            .Where(g => g.Count() >= 2 && g.Count() == all.Count(a => (a.BundleKey, a.BundleRun) == g.Key) && AgentTexts.Catalog.ContainsKey($"bundle_{g.Key.BundleKey}"))
            .Select(g => new AgentBundleDto(AgentTexts.Render(texts, $"bundle_{g.Key.BundleKey}"), g.Select(x => x.Index).ToList()))
            .ToList();
}
