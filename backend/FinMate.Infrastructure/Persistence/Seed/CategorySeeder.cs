using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.Persistence.Seed;

public static class CategorySeeder
{
    // Slug phải khớp đúng taxonomy category_slug mà AI Service trả về (ARCHITECTURE.md §3.3).
    private static readonly (string Slug, string Name, string IconName)[] Categories =
    {
        ("food", "Ăn uống", "restaurant"),
        ("transport", "Di chuyển", "directions_car"),
        ("shopping", "Mua sắm", "shopping_bag"),
        ("education", "Giáo dục", "school"),
        ("housing", "Nhà ở", "home"),
        ("bills", "Hóa đơn", "receipt"),
        ("entertainment", "Giải trí", "movie"),
        ("health", "Sức khỏe", "favorite"),
        ("family", "Gia đình", "family_restroom"),
        ("income", "Thu nhập", "payments"),
        (Category.LoanSlug, "Cho vay / Mượn", "handshake"),
        ("other", "Khác", "category"),
    };

    // Danh mục con mặc định (cha, slug, tên, icon). Chỉ là điểm xuất phát: admin thêm, đổi cha, tắt hoặc đổi tên được trên trang quản trị,
    // và bộ nạp chỉ thêm slug còn thiếu nên không ghi đè những gì admin đã sửa.
    private static readonly (string Parent, string Slug, string Name, string IconName)[] Children =
    {
        ("food", "food_dining_out", "Ăn ngoài", "restaurant"),
        ("food", "food_groceries", "Đi chợ, nấu ăn", "shopping_basket"),
        ("food", "food_coffee", "Cà phê, trà sữa", "local_cafe"),
        ("transport", "transport_fuel", "Xăng xe", "local_gas_station"),
        ("transport", "transport_parking", "Gửi xe, phí đường", "local_parking"),
        ("transport", "transport_ride_hailing", "Taxi, xe công nghệ", "local_taxi"),
        ("shopping", "shopping_clothes", "Quần áo", "checkroom"),
        ("shopping", "shopping_cosmetics", "Mỹ phẩm", "face"),
        ("shopping", "shopping_household", "Đồ gia dụng", "chair"),
        ("housing", "housing_rent", "Tiền nhà", "home"),
        ("housing", "housing_maintenance", "Sửa chữa, bảo trì", "build"),
        ("bills", "bills_electricity_water", "Điện, nước", "bolt"),
        ("bills", "bills_internet_phone", "Internet, điện thoại", "wifi"),
        ("entertainment", "entertainment_subscriptions", "Dịch vụ đăng ký", "subscriptions"),
        ("entertainment", "entertainment_social", "Giao lưu, vui chơi", "celebration"),
        ("health", "health_medical", "Khám chữa bệnh", "medical_services"),
        ("health", "health_fitness", "Thể thao, làm đẹp", "fitness_center"),
        ("education", "education_tuition", "Học phí", "school"),
        ("education", "education_books", "Sách, khóa học", "menu_book"),
        ("income", "income_salary", "Tiền lương", "payments"),
        ("income", "income_allowance", "Tiền phụ cấp", "savings"),
        ("income", "income_bonus", "Tiền thưởng", "card_giftcard"),
        ("income", "income_side", "Thu nhập phụ", "work"),
        ("income", "income_investment", "Đầu tư", "trending_up"),
        ("income", "income_temporary", "Thu nhập tạm thời", "volunteer_activism"),
    };

    /// <param name="includeChildren">
    /// Phase 108: gieo 25 danh mục con mặc định chỉ khi <c>features.categoryHierarchy</c> bật. Đang tắt vì con chưa được cộng vào cha ở ngân sách,
    /// cảnh báo, kế hoạch, dự báo, bất thường và báo cáo (điều kiện bật lại ở <c>.context/TASKS.md</c> Phase 108). Code giữ nguyên để bật lại không phải viết lại.
    /// </param>
    public static async Task SeedAsync(FinMateDbContext context, CancellationToken ct = default, bool includeChildren = false, ILogger? logger = null)
    {
        var existingSlugs = await context.Categories
            .Where(c => c.UserId == null)
            .Select(c => c.Slug)
            .ToListAsync(ct);

        var now = DateTimeOffset.UtcNow;
        foreach (var category in Categories)
        {
            if (existingSlugs.Contains(category.Slug))
            {
                continue;
            }

            context.Categories.Add(new Category
            {
                UserId = null,
                Name = category.Name,
                Slug = category.Slug,
                IconName = category.IconName,
                Kind = category.Slug == "income" ? Category.KindIncome : Category.KindExpense,
                IsSystem = true,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await context.SaveChangesAsync(ct);

        if (!includeChildren)
        {
            return;
        }

        var all = await context.Categories.Where(c => c.UserId == null).ToListAsync(ct);
        foreach (var (parentSlug, slug, name, icon) in Children)
        {
            var parent = all.FirstOrDefault(c => c.Slug == parentSlug);
            if (parent is null || all.Any(c => c.Slug == slug))
            {
                continue;
            }

            // Review PR #64 (P2-2): cha đã là con của danh mục khác (admin đổi) hoặc đã tắt thì bỏ qua con này. Gieo dưới đó sẽ bị trigger chặn
            // và làm hỏng cả lượt khởi động. Chỉ ghi slug, không ghi dữ liệu người dùng.
            if (parent.ParentCategoryId is not null || !parent.IsActive)
            {
                logger?.LogWarning("Category seeder skipped default child {ChildSlug}: parent {ParentSlug} is a child or inactive", slug, parentSlug);
                continue;
            }

            context.Categories.Add(new Category
            {
                UserId = null,
                Name = name,
                Slug = slug,
                IconName = icon,
                Kind = parent.Kind,
                ParentCategoryId = parent.Id,
                IsSystem = true,
                IsActive = true,
                CreatedAt = now,
                UpdatedAt = now,
            });
        }

        await context.SaveChangesAsync(ct);
    }
}
