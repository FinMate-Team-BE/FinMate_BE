using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Lượt soát thứ hai PR #64 (F1): <c>20261209000000_CategoryTreeLock</c> lấy khoá cây ở MỌI lần trigger chạy. Trigger khai báo
    /// <c>UPDATE OF parent_category_id, kind</c>, nhưng <c>CategoryRepository.UpdateAsync</c> dùng <c>Categories.Update()</c> nên mọi lần đổi tên, đổi
    /// biểu tượng hay bật/tắt đều đưa hai cột này vào SET (giá trị không đổi) và phải chờ khoá của một lần sửa cây đang chạy.
    /// Bản này chỉ lấy khoá khi trigger thật sự kiểm cây: INSERT có cha, hoặc UPDATE đổi <c>parent_category_id</c> hay <c>kind</c>.
    /// Các lần ghi không lấy khoá cũng không thể tạo cây sai (không thêm cạnh cha–con, không đổi loại), nên P2-8 vẫn đúng.
    /// Migration cũ không sửa vì có thể đã chạy ở môi trường dùng chung. Không đổi model nên không có Designer/snapshot.
    /// </summary>
    [DbContext(typeof(FinMateDbContext))]
    [Migration("20261210000000_CategoryTreeLockWhenChecking")]
    public partial class CategoryTreeLockWhenChecking : Migration
    {
        private const string Constraint = "chk_categories_hierarchy";

        private const string AlwaysLock = "PERFORM pg_advisory_xact_lock(hashtext('categories_tree'));";

        private const string LockWhenChecking = """
            IF (TG_OP = 'INSERT' AND NEW.parent_category_id IS NOT NULL)
               OR (TG_OP = 'UPDATE' AND (NEW.parent_category_id IS DISTINCT FROM OLD.parent_category_id OR NEW.kind IS DISTINCT FROM OLD.kind)) THEN
                PERFORM pg_advisory_xact_lock(hashtext('categories_tree'));
            END IF;
            """;

        private static readonly string Template = $$"""
            CREATE OR REPLACE FUNCTION categories_hierarchy_guard() RETURNS trigger AS $$
            DECLARE
                p categories%ROWTYPE;
            BEGIN
                @@LOCK@@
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

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql(Template.Replace("@@LOCK@@", LockWhenChecking));

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql(Template.Replace("@@LOCK@@", AlwaysLock));
    }
}
