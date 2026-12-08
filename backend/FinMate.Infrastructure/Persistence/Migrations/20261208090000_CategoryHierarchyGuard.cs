using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phase 109: chặn ở DB cây danh mục sai, sau lớp kiểm của ứng dụng (luôn chạy trước và trả 422 có mã lỗi). R1: một cấp — cha không có cha,
    /// danh mục đang có con không nhận cha. R2: con cùng loại với cha; đổi loại của cha còn con khác loại thì lỗi. R7: "Cho vay / Mượn" không có con.
    /// Trigger chỉ kiểm khi <c>parent_category_id</c> hay <c>kind</c> đổi, nên dòng cũ (nếu có) vẫn sửa được cột khác. Lỗi SQLSTATE 23514 như CHECK.
    /// Guard: đếm dòng đang vi phạm và chỉ báo SỐ LƯỢNG (không id, không tên); dọn dữ liệu cũ là việc riêng, phải hỏi trước vì DB dùng chung.
    /// Không đổi model nên không có Designer/snapshot.
    /// </summary>
    [DbContext(typeof(FinMateDbContext))]
    [Migration("20261208090000_CategoryHierarchyGuard")]
    public partial class CategoryHierarchyGuard : Migration
    {
        private const string Constraint = "chk_categories_hierarchy";

        private static readonly string Function = $$"""
            CREATE OR REPLACE FUNCTION categories_hierarchy_guard() RETURNS trigger AS $$
            DECLARE
                p categories%ROWTYPE;
            BEGIN
                IF NEW.parent_category_id IS NOT NULL
                   AND (TG_OP = 'INSERT' OR NEW.parent_category_id IS DISTINCT FROM OLD.parent_category_id OR NEW.kind IS DISTINCT FROM OLD.kind) THEN
                    SELECT * INTO p FROM categories WHERE id = NEW.parent_category_id;
                    IF p.parent_category_id IS NOT NULL THEN
                        RAISE EXCEPTION 'parent category already has a parent' USING ERRCODE = '23514', CONSTRAINT = '{{Constraint}}';
                    END IF;
                    IF p.kind IS DISTINCT FROM NEW.kind THEN
                        RAISE EXCEPTION 'child category kind must match its parent' USING ERRCODE = '23514', CONSTRAINT = '{{Constraint}}';
                    END IF;
                    IF p.user_id IS NULL AND p.slug = '{{Category.LoanSlug}}' THEN
                        RAISE EXCEPTION 'loan category cannot have children' USING ERRCODE = '23514', CONSTRAINT = '{{Constraint}}';
                    END IF;
                    IF EXISTS (SELECT 1 FROM categories c WHERE c.parent_category_id = NEW.id) THEN
                        RAISE EXCEPTION 'a category with children cannot become a child' USING ERRCODE = '23514', CONSTRAINT = '{{Constraint}}';
                    END IF;
                END IF;
                IF TG_OP = 'UPDATE' AND NEW.kind IS DISTINCT FROM OLD.kind
                   AND EXISTS (SELECT 1 FROM categories c WHERE c.parent_category_id = NEW.id AND c.kind IS DISTINCT FROM NEW.kind) THEN
                    RAISE EXCEPTION 'parent kind must match its children' USING ERRCODE = '23514', CONSTRAINT = '{{Constraint}}';
                END IF;
                RETURN NEW;
            END;
            $$ LANGUAGE plpgsql;
            """;

        private static readonly string Guard = $$"""
            DO $$
            DECLARE
                bad integer;
            BEGIN
                SELECT count(*) INTO bad
                FROM categories c JOIN categories p ON p.id = c.parent_category_id
                WHERE p.parent_category_id IS NOT NULL
                   OR p.kind IS DISTINCT FROM c.kind
                   OR (p.user_id IS NULL AND p.slug = '{{Category.LoanSlug}}');
                IF bad > 0 THEN
                    RAISE NOTICE 'CategoryHierarchyGuard: % existing category row(s) break the tree rules; the trigger only checks future changes', bad;
                END IF;
            END $$;
            """;

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(Guard);
            migrationBuilder.Sql(Function);
            migrationBuilder.Sql(
                "CREATE TRIGGER trg_categories_hierarchy_guard BEFORE INSERT OR UPDATE OF parent_category_id, kind ON categories "
                + "FOR EACH ROW EXECUTE FUNCTION categories_hierarchy_guard();");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_categories_hierarchy_guard ON categories;");
            migrationBuilder.Sql("DROP FUNCTION IF EXISTS categories_hierarchy_guard();");
        }
    }
}
