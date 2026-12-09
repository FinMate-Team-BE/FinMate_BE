using FinMate.Domain.Entities;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace FinMate.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Phase 111 (chủ sản phẩm chốt 2026-12-09): năm cách tỷ lệ cứng bị loại khỏi shortlist khi có <c>occasional_shortfall</c>, như đã loại khi có
    /// <c>cash_shortfall</c> (file .md: người thiếu hụt dòng tiền không bị gợi ý tỷ lệ cứng hay tiết kiệm trước). <c>FinanceMethodSeeder</c> chỉ thêm
    /// cách chưa có, nên DB đang chạy nhận quy tắc qua đây. Chỉ chạm khoá <c>excludes</c> của đúng năm <c>code</c>: trọng số và các phần admin đã sửa
    /// giữ nguyên; đã có signal thì không thêm trùng. Dòng thật sự được thêm signal thì tăng <c>version</c> (mỗi gợi ý lưu version của từng cách để
    /// truy ngược điều kiện chọn) và đặt <c>updated_at = now()</c>; dòng không đổi giữ nguyên cả hai. Down gỡ signal khỏi năm cách đó (kể cả khi nó có
    /// từ trước Up, vì không phân biệt được) và cũng TĂNG <c>version</c> của đúng những dòng được gỡ: version chỉ tăng, nên không bao giờ hai bộ điều kiện
    /// khác nhau dùng chung một version. Dòng có sẵn signal từ trước Up cũng đúng: Up không đổi nó, Down đổi nó nên version tăng. Down KHÔNG khôi phục
    /// <c>updated_at</c> (không còn biết giá trị cũ), nên dòng đã đổi giữ thời điểm của Up. Không đổi model nên không có Designer/snapshot.
    /// </summary>
    [DbContext(typeof(FinMateDbContext))]
    [Migration("20261211000000_ExcludeFixedRatioMethodsOnOccasionalShortfall")]
    public partial class ExcludeFixedRatioMethodsOnOccasionalShortfall : Migration
    {
        private const string Signal = FinanceSignals.OccasionalShortfall;

        private static readonly string Codes = string.Join(", ", new[]
        {
            FinanceMethodCodes.CategoryBudget, FinanceMethodCodes.Rule702010, FinanceMethodCodes.Rule8020, FinanceMethodCodes.SixJars, FinanceMethodCodes.GoalFund,
        }.Select(c => $"'{c}'"));

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql($"""
                UPDATE finance_methods
                SET eligibility = jsonb_set(eligibility, ARRAY['excludes'], COALESCE(eligibility->'excludes', '[]'::jsonb) || '["{Signal}"]'::jsonb, true),
                    version = version + 1,
                    updated_at = now()
                WHERE code IN ({Codes})
                  AND NOT (COALESCE(eligibility->'excludes', '[]'::jsonb) ? '{Signal}');
                """);

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
            => migrationBuilder.Sql($"""
                UPDATE finance_methods
                SET eligibility = jsonb_set(eligibility, ARRAY['excludes'],
                    (SELECT COALESCE(jsonb_agg(e ORDER BY i), '[]'::jsonb)
                     FROM jsonb_array_elements(eligibility->'excludes') WITH ORDINALITY AS x(e, i)
                     WHERE e <> '"{Signal}"'::jsonb)),
                    version = version + 1
                WHERE code IN ({Codes})
                  AND jsonb_typeof(eligibility->'excludes') = 'array'
                  AND eligibility->'excludes' ? '{Signal}';
                """);
    }
}
