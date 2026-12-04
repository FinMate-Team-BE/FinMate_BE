using System.Globalization;
using System.Text;
using System.Text.Json;

namespace FinMate.Application.Agent;

/// <summary>
/// Gộp kết quả của một lần chạy công cụ (một bước kế hoạch) vào câu trả lời. Một câu có thể chạy cùng công cụ hai lần ("2 tỷ trong 3 năm, còn 3 tỷ trong 5 năm?"),
/// và hai lần chạy dùng cùng id bằng chứng và cùng khóa gói (review PR #61, P1-1). Quy tắc:
/// <list type="bullet">
/// <item>Bằng chứng khử trùng theo (lần chạy, id): cùng id mà nội dung giống hệt (cùng khóa, số, chữ, đơn vị) là một sự thật, giữ một bản; nội dung khác thì bản của lần
/// chạy sau đổi id thành <c>{id}~{lần chạy}</c> và mọi thẻ của lần chạy đó trỏ theo id mới, nên thẻ luôn trỏ đúng số của chính nó.</item>
/// <item>Trong CÙNG một lần chạy, id lặp lại thì giữ bản đầu và bỏ bản sau (như trước khi có quy tắc lần chạy), nên thẻ của lần chạy trỏ vào bản đầu.</item>
/// <item>Thẻ có gói mang số lần chạy (<see cref="SuggestedActionDto.BundleRun"/>), nên <see cref="AgentBundles"/> tách gói theo (khóa, lần chạy).</item>
/// <item>Một bước cùng công cụ và cùng tham số (sau khi chuẩn hóa, <see cref="StepKey"/>) với lần chạy đã thành công trong lượt thì không chạy lại: lập kế hoạch lại
/// sau một bước bị từ chối thường lặp lại bước đã chạy được, và một lần chạy mới sẽ đẻ nút trùng chiếm chỗ trong trần số nút (lượt cuối review, N1).</item>
/// </list>
/// </summary>
public static class AgentRuns
{
    /// <summary>Khóa (công cụ, tham số chuẩn hóa): thuộc tính sắp theo tên ở mọi cấp, số nguyên viết như số nguyên, nên thứ tự trường và <c>36</c> / <c>36.0</c> không tạo khóa khác.</summary>
    public static string StepKey(string tool, JsonElement args)
    {
        var builder = new StringBuilder(tool).Append('|');
        Canonical(args, builder);
        return builder.ToString();
    }

    private static void Canonical(JsonElement value, StringBuilder builder)
    {
        switch (value.ValueKind)
        {
            case JsonValueKind.Object:
                builder.Append('{');
                foreach (var property in value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal))
                {
                    builder.Append(JsonSerializer.Serialize(property.Name)).Append(':');
                    Canonical(property.Value, builder);
                    builder.Append(',');
                }

                builder.Append('}');
                break;
            case JsonValueKind.Array:
                builder.Append('[');
                foreach (var item in value.EnumerateArray())
                {
                    Canonical(item, builder);
                    builder.Append(',');
                }

                builder.Append(']');
                break;
            case JsonValueKind.Number:
                builder.Append(value.TryGetDecimal(out var number) && number == decimal.Truncate(number) ? decimal.Truncate(number).ToString(CultureInfo.InvariantCulture) : value.GetRawText());
                break;
            default:
                builder.Append(value.GetRawText());
                break;
        }
    }

    public static void Merge(int run, IReadOnlyList<Evidence> runEvidence, IReadOnlyList<SuggestedActionDto>? runActions, List<Evidence> evidence, List<SuggestedActionDto> actions)
    {
        var renamed = new Dictionary<string, string>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in runEvidence)
        {
            if (!seen.Add(item.Id))
            {
                continue; // id lặp lại trong cùng lần chạy: giữ bản đầu, thẻ trỏ vào nó
            }

            var existing = evidence.FirstOrDefault(e => e.Id == item.Id);
            if (existing is null)
            {
                evidence.Add(item);
                continue;
            }

            if (SameFact(existing, item))
            {
                continue; // cùng sự thật từ lần chạy trước: một bằng chứng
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
