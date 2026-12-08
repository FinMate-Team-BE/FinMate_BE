using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Review PR #64 (P2-8): hai lần sửa cây danh mục chạy song song (A đặt X dưới P, B đặt P dưới Q) có thể cùng qua kiểm tra khi chưa thấy
    /// nhau và tạo cây ba cấp. Trigger giữ MỘT khoá advisory chung cho mọi sửa cha/loại trên <c>categories</c>, lấy TRƯỚC khi đọc để câu đọc sau
    /// khoá thấy dữ liệu đã commit của người kia (READ COMMITTED: mỗi câu lệnh có snapshot riêng). Khoá giữ tới hết giao dịch.
    /// Thay hàm bằng <c>CREATE OR REPLACE</c>: migration cũ không sửa vì có thể đã chạy ở môi trường dùng chung.
    /// Không đổi model nên không có Designer/snapshot.
    /// </summary>
    [DbContext(typeof(FinMateDbContext))]
    [Migration("20261209000000_CategoryTreeLock")]
    public partial class CategoryTreeLock : Migration
    {
        private const string Constraint = "chk_categories_hierarchy";

        /// <summary>Khoá chung cho cây danh mục. Hàm hash cố định nên mọi phiên đều tranh cùng một khoá.</summary>
        private const string TreeLock = "PERFORM pg_advisory_xact_lock(hashtext('categories_tree'));";

        private static readonly string Function = $$"""
            CREATE OR REPLACE FUNCTION categories_hierarchy_guard() RETURNS trigger AS $$
            DECLARE
                p categories%ROWTYPE;
            BEGIN
                {{TreeLock}}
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

        /// <summary>Hàm trước migration này (không có khoá), để Down khôi phục đúng.</summary>
        private static readonly string PreviousFunction = Function.Replace(TreeLock, "");

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql(Function);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql(PreviousFunction);
    }
}
