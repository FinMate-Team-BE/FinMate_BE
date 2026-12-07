using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.Categories;

/// <summary>
/// Phase 109: MỘT chỗ mở rộng danh mục cha–con (một cấp, R1). <c>parentOf</c> là bản đồ con → cha; rỗng khi cờ
/// <c>features.categoryHierarchy</c> tắt, nên mọi hàm trả đúng như khi chưa có cây.
/// </summary>
public static class CategoryScope
{
    /// <summary>Đi xuống: {id} ∪ con(id). Dùng để lọc giao dịch theo danh mục.</summary>
    public static IReadOnlyList<Guid> Expand(Guid id, IReadOnlyDictionary<Guid, Guid> parentOf)
        => [id, .. parentOf.Where(p => p.Value == id).Select(p => p.Key)];

    /// <summary>Đi lên: {id} ∪ cha(id). Dùng để tìm các ngân sách mà một giao dịch ở danh mục id chạm vào.</summary>
    public static IReadOnlyList<Guid> WithParent(Guid id, IReadOnlyDictionary<Guid, Guid> parentOf)
        => parentOf.TryGetValue(id, out var parent) ? [id, parent] : [id];

    /// <summary>Danh mục <paramref name="categoryId"/> có thuộc phạm vi <paramref name="scopeId"/> không: chính nó, hoặc là con của nó.</summary>
    public static bool Covers(Guid scopeId, Guid? categoryId, IReadOnlyDictionary<Guid, Guid> parentOf)
        => categoryId is { } id && (id == scopeId || (parentOf.TryGetValue(id, out var parent) && parent == scopeId));

    /// <summary>Danh mục nhận số của <paramref name="id"/> khi gom theo cha.</summary>
    public static Guid Root(Guid id, IReadOnlyDictionary<Guid, Guid> parentOf)
        => parentOf.TryGetValue(id, out var parent) ? parent : id;

    /// <summary>Cộng số của con vào cha. Tổng các dòng không đổi (không đếm hai lần).</summary>
    public static Dictionary<Guid, long> RollUp(IReadOnlyDictionary<Guid, long> rows, IReadOnlyDictionary<Guid, Guid> parentOf)
    {
        var result = new Dictionary<Guid, long>();
        foreach (var (id, amount) in rows)
        {
            var root = Root(id, parentOf);
            result[root] = result.GetValueOrDefault(root) + amount;
        }

        return result;
    }
}

/// <summary>
/// Bản đồ cha–con theo cờ, nạp tối đa một lần cho mỗi user trong một request (scoped). Cờ tắt thì không chạm DB.
/// <c>userId</c> = danh mục con hệ thống + con riêng của user đó; null = con hệ thống + con riêng của mọi user (ngân sách nhóm).
/// </summary>
public interface ICategoryScope
{
    Task<IReadOnlyDictionary<Guid, Guid>> ParentMapAsync(Guid? userId, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> ExpandAsync(Guid? userId, Guid categoryId, CancellationToken ct = default);
    Task<IReadOnlyList<Guid>> WithParentAsync(Guid? userId, Guid categoryId, CancellationToken ct = default);

    /// <summary>
    /// Gom các dòng chi/thu theo danh mục của con vào dòng của cha (mang tên và slug của cha). Tổng không đổi; dòng "chưa phân loại" giữ nguyên.
    /// Cờ tắt = trả đúng <paramref name="rows"/>. Dùng cho số "theo danh mục" mà người dùng hỏi theo cha: trợ lý, trọng số kế hoạch, thống kê chat.
    /// </summary>
    Task<List<CategorySpend>> RollUpAsync(Guid userId, IReadOnlyList<CategorySpend> rows, CancellationToken ct = default);
}

public sealed class CategoryScopeProvider(ICategoryRepository categories, ISystemConfigProvider config) : ICategoryScope
{
    private static readonly IReadOnlyDictionary<Guid, Guid> Empty = new Dictionary<Guid, Guid>();
    private readonly Dictionary<Guid, IReadOnlyDictionary<Guid, Guid>> _maps = [];
    private bool? _enabled;

    public async Task<IReadOnlyDictionary<Guid, Guid>> ParentMapAsync(Guid? userId, CancellationToken ct = default)
    {
        _enabled ??= (await config.GetAsync(ct)).Document.Features.CategoryHierarchy;
        if (_enabled != true)
        {
            return Empty;
        }

        var key = userId ?? Guid.Empty;
        if (!_maps.TryGetValue(key, out var map))
        {
            _maps[key] = map = await categories.GetParentMapAsync(userId, ct);
        }

        return map;
    }

    public async Task<IReadOnlyList<Guid>> ExpandAsync(Guid? userId, Guid categoryId, CancellationToken ct = default)
        => CategoryScope.Expand(categoryId, await ParentMapAsync(userId, ct));

    public async Task<IReadOnlyList<Guid>> WithParentAsync(Guid? userId, Guid categoryId, CancellationToken ct = default)
        => CategoryScope.WithParent(categoryId, await ParentMapAsync(userId, ct));

    public async Task<List<CategorySpend>> RollUpAsync(Guid userId, IReadOnlyList<CategorySpend> rows, CancellationToken ct = default)
    {
        var parentOf = await ParentMapAsync(userId, ct);
        if (parentOf.Count == 0 || !rows.Any(r => r.CategoryId is { } c && parentOf.ContainsKey(c)))
        {
            return [.. rows];
        }

        var result = new List<CategorySpend>();
        foreach (var group in rows.GroupBy(r => r.CategoryId is { } c ? CategoryScope.Root(c, parentOf) : (Guid?)null))
        {
            var own = group.FirstOrDefault(r => r.CategoryId == group.Key);
            var parent = own is null && group.Key is { } id ? await categories.GetByIdAsync(id, ct) : null;
            result.Add(new CategorySpend(
                group.Key, own?.CategoryName ?? parent?.Name, own?.CategorySlug ?? parent?.Slug, group.Sum(r => r.SpentCents), group.Sum(r => r.TransactionCount)));
        }

        return result;
    }
}

/// <summary>
/// Phase 109 (R4): đổi cha của một danh mục thì kỳ ngân sách ĐANG CHẠY của cha cũ và cha mới (mọi user, mọi nhóm) phải tính lại. Chỉ xếp hàng một
/// job (danh mục hệ thống chạm nhiều người); không bao giờ ném lỗi vào thao tác đã lưu. Kỳ đã đóng giữ nguyên.
/// </summary>
public interface ICategoryBudgetRecomputeTrigger
{
    void Enqueue(IReadOnlyCollection<Guid> categoryIds);
}
