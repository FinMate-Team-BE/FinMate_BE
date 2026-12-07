using FinMate.Domain.Entities;

namespace FinMate.Application.FinanceMethods;

/// <summary>Một nhóm trong bảng phân bổ của phương pháp. <paramref name="Pct"/> là giá trị HIỆU LỰC của tham số <paramref name="Key"/>; null khi nhóm không gắn tham số.</summary>
public sealed record PlanGroup(string? Key, string Label, string Kind, IReadOnlyList<string> Categories, int? Pct);

/// <param name="FixedByCategory">Khoản cố định khai trong khảo sát, theo slug danh mục (tiền nhà, hóa đơn). Không bao giờ bị co.</param>
/// <param name="FixedOtherVnd">Khoản cố định không thuộc danh mục chi nào (trả nợ).</param>
/// <param name="DeclaredFlexible">Chi linh hoạt khai báo theo slug, đã đổi từ khoảng % ra đồng và làm tròn xuống nghìn.</param>
/// <param name="Groups">Bảng phân bổ; rỗng = một nhóm chi không trần chứa mọi danh mục.</param>
/// <param name="GoalsPerMonthVnd">Tổng tiền cần để dành mỗi tháng cho các mục tiêu tiết kiệm đang chạy (công thức của <c>GoalFeasibilityCalculator</c>); 0 = không có mục tiêu có hạn.</param>
/// <param name="CategoryWeights">Trọng số chia phần còn lại cho nhóm chi KHÔNG có trần (theo slug): chi tiêu thật của người dùng, hoặc mẫu admin. Null/rỗng = không có cơ sở, không gợi ý.</param>
public sealed record PlanInput(
    long IncomeVnd,
    IReadOnlyDictionary<string, long> FixedByCategory,
    long FixedOtherVnd,
    IReadOnlyDictionary<string, long> DeclaredFlexible,
    IReadOnlyList<PlanGroup> Groups,
    IReadOnlyDictionary<string, long>? CategoryWeights = null,
    long GoalsPerMonthVnd = 0);

/// <param name="DeclaredVnd">Cố định + linh hoạt người dùng khai.</param>
/// <param name="LimitVnd">Hạn mức đề xuất = cố định + linh hoạt sau khi co cho vừa trần nhóm.</param>
/// <param name="Suggested">Người dùng chưa khai gì cho nhóm này: hạn mức là phần chia của trần nhóm theo phương pháp, không phải số họ khai.</param>
public sealed record PlanCategoryLine(string Slug, string? GroupKey, long FixedVnd, long DeclaredVnd, long LimitVnd, long ReducedByVnd, bool Suggested = false, string? GroupLabel = null);

public sealed record FinancialPlan(
    long IncomeVnd,
    long FixedVnd,
    long PlannedSpendVnd,
    long SurplusVnd,
    long SaveTargetVnd,
    IReadOnlyList<PlanCategoryLine> Categories,
    IReadOnlyList<string> Warnings);

/// <summary>
/// Kế hoạch tháng từ số liệu khảo sát và bảng phân bổ của phương pháp (đặc tả 2026-11-23-onboarding-financial-plan-design.md §6). Hàm thuần, tất định:
/// mọi số tiền do code tính, không bao giờ do LLM. Mọi số làm tròn XUỐNG nghìn đồng; phần lẻ rơi vào số dư nên kế hoạch + dư luôn bằng thu nhập.
/// </summary>
public static class FinancialPlanCalculator
{
    public const string WarningDeficit = "deficit";
    public const string WarningBelowSaveTarget = "below_save_target";
    public const string WarningGoalsExceedSurplus = "goals_exceed_surplus";
    public const string WarningFixedExceedsGroupPrefix = "fixed_exceeds_group:";

    private const long Rounding = 1_000;

    public static FinancialPlan Calculate(PlanInput input)
    {
        var income = input.IncomeVnd;
        var warnings = new List<string>();
        var declaredSlugs = input.FixedByCategory.Keys.Union(input.DeclaredFlexible.Keys).ToList();
        var suggested = SuggestForUndeclaredGroups(input, income);
        var slugs = declaredSlugs.Concat(suggested.Keys.Where(s => !declaredSlugs.Contains(s))).ToList();
        long FixedOf(string slug) => input.FixedByCategory.GetValueOrDefault(slug);
        long FlexOf(string slug) => input.DeclaredFlexible.GetValueOrDefault(slug);

        // Mặc định: giữ nguyên chi khai báo (không đẩy người dùng tiêu nhiều lên cho đủ trần); khoản chưa khai thì lấy phần được gợi ý.
        var flexLimit = slugs.ToDictionary(s => s, s => suggested.TryGetValue(s, out var share) ? share : FlexOf(s));
        var groupOf = new Dictionary<string, string?>();
        var labelOf = new Dictionary<string, string>();

        foreach (var group in input.Groups.Where(g => g.Kind == AllocationKinds.Spend))
        {
            var members = group.Categories.Where(slugs.Contains).ToList();
            foreach (var slug in members)
            {
                groupOf[slug] = group.Key;
                labelOf.TryAdd(slug, group.Label);
            }

            if (group.Key is null || group.Pct is not { } pct)
            {
                continue;
            }

            var cap = RoundDown(Percent(income, pct));
            var fixedTotal = members.Sum(FixedOf);
            var flexTotal = members.Sum(FlexOf);
            if (fixedTotal + flexTotal <= cap)
            {
                continue;
            }

            if (fixedTotal > cap)
            {
                warnings.Add(WarningFixedExceedsGroupPrefix + group.Key);
            }

            var room = Math.Max(0, cap - fixedTotal);
            foreach (var slug in members.Where(s => FlexOf(s) > 0))
            {
                // Int128: khai báo (≤ 1e11) × room (≤ 1e11) vượt long.
                flexLimit[slug] = RoundDown((long)((Int128)FlexOf(slug) * room / flexTotal));
            }
        }

        var lines = slugs
            .Select(slug =>
            {
                var declared = FixedOf(slug) + FlexOf(slug);
                var limit = FixedOf(slug) + flexLimit[slug];
                return new PlanCategoryLine(slug, groupOf.GetValueOrDefault(slug), FixedOf(slug), declared, limit, Math.Max(0, declared - limit), suggested.ContainsKey(slug), labelOf.GetValueOrDefault(slug));
            })
            .OrderByDescending(l => l.LimitVnd)
            .ThenBy(l => l.Slug, StringComparer.Ordinal)
            .ToList();

        var plannedSpend = lines.Sum(l => l.LimitVnd) + input.FixedOtherVnd;
        var surplus = income - plannedSpend;
        var saveTarget = input.Groups
            .Where(g => g.Kind == AllocationKinds.Save && g.Pct is not null)
            .Sum(g => RoundDown(Percent(income, g.Pct!.Value)));

        if (surplus < 0)
        {
            warnings.Add(WarningDeficit);
        }
        else if (surplus < saveTarget)
        {
            warnings.Add(WarningBelowSaveTarget);
        }

        // Đang thiếu thì đã có cảnh báo "deficit"; ngoài trường hợp đó, các mục tiêu cần nhiều hơn phần dư thì kế hoạch này không đủ để góp.
        if (surplus >= 0 && input.GoalsPerMonthVnd > surplus)
        {
            warnings.Add(WarningGoalsExceedSurplus);
        }

        return new FinancialPlan(
            income,
            input.FixedByCategory.Values.Sum() + input.FixedOtherVnd,
            plannedSpend,
            surplus,
            saveTarget,
            lines,
            warnings);
    }

    /// <summary>
    /// Người dùng CHƯA KHAI chi linh hoạt nào (từ khi khảo sát rút gọn không còn hỏi chi theo nhóm): kế hoạch không được trống, nên với mỗi nhóm chi có trần
    /// (thu nhập × %), lấy phần trần CÒN LẠI sau khi trừ các khoản cố định của nhóm (cố định không bao giờ bị co) và chia đều cho các danh mục của nhóm chưa có
    /// khoản cố định, làm tròn xuống nghìn đồng. Hết chỗ (cố định đã chiếm hết trần) thì không gợi ý gì cho nhóm đó.
    /// Chỉ cần khai MỘT khoản chi linh hoạt thì không gợi ý gì (giữ đúng số họ khai, không thêm số họ không nói). Chia đều là mặc định đơn giản; sửa từng khoản được.
    /// </summary>
    private static Dictionary<string, long> SuggestForUndeclaredGroups(PlanInput input, long income)
    {
        var groups = input.Groups;
        var fixedByCategory = input.FixedByCategory;
        var result = new Dictionary<string, long>();
        if (input.DeclaredFlexible.Count > 0)
        {
            return result;
        }

        foreach (var group in groups.Where(g => g.Kind == AllocationKinds.Spend && g.Key is not null && g.Pct is not null && g.Categories.Count > 0))
        {
            var cap = RoundDown(Percent(income, group.Pct!.Value));
            var room = Math.Max(0, cap - group.Categories.Sum(slug => fixedByCategory.GetValueOrDefault(slug)));
            var free = group.Categories.Where(slug => fixedByCategory.GetValueOrDefault(slug) == 0 && !result.ContainsKey(slug)).ToList();
            var share = free.Count == 0 ? 0 : RoundDown(room / free.Count);
            if (share <= 0)
            {
                continue;
            }

            foreach (var slug in free)
            {
                result[slug] = share;
            }
        }

        // Nhóm chi KHÔNG có trần (Dòng tiền, Phong bì, Zero-based...): phần còn lại sau khoản cố định, phần để dành của phương pháp và trần các nhóm có trần khác
        // chia cho các danh mục chưa có khoản cố định theo CategoryWeights (chi tiêu thật của người dùng, không có thì mẫu admin). Không có cơ sở thì không gợi ý.
        var weights = input.CategoryWeights;
        if (weights is null || weights.Count == 0)
        {
            return result;
        }

        var saveTarget = groups.Where(g => g.Kind == AllocationKinds.Save && g.Pct is not null).Sum(g => RoundDown(Percent(income, g.Pct!.Value)));
        var otherCaps = groups.Where(g => g.Kind == AllocationKinds.Spend && g.Pct is not null).Sum(g => RoundDown(Percent(income, g.Pct!.Value)));
        var pool = income - fixedByCategory.Values.Sum() - input.FixedOtherVnd - saveTarget - otherCaps;
        // Mọi nhóm không trần dùng CHUNG một phần còn lại: chuẩn hóa trọng số trên tất cả danh mục của chúng, không để mỗi nhóm chia riêng cả phần còn lại.
        var shared = groups.Where(g => g.Kind == AllocationKinds.Spend && g.Pct is null && g.Categories.Count > 0)
            .SelectMany(g => g.Categories)
            .Where(slug => fixedByCategory.GetValueOrDefault(slug) == 0 && weights.GetValueOrDefault(slug) > 0 && !result.ContainsKey(slug))
            .Distinct()
            .ToList();
        var total = (Int128)shared.Sum(slug => weights[slug]);
        if (pool <= 0 || total == 0)
        {
            return result;
        }

        foreach (var slug in shared)
        {
            var share = RoundDown((long)((Int128)pool * weights[slug] / total));
            if (share > 0)
            {
                result[slug] = share;
            }
        }

        return result;
    }

    private static long Percent(long amount, int pct) => (long)((Int128)amount * pct / 100);

    private static long RoundDown(long amount) => amount / Rounding * Rounding;
}
