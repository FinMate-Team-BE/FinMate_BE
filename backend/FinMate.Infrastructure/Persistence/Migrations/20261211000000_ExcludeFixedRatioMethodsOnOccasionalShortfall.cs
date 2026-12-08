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
    /// giữ nguyên; đã có signal thì không thêm trùng. Không tăng <c>version</c>, không đổi <c>updated_at</c>. Down gỡ signal khỏi năm cách đó (kể cả
    /// khi nó có từ trước Up, vì không phân biệt được). Không đổi model nên không có Designer/snapshot.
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
                SET eligibility = jsonb_set(eligibility, ARRAY['excludes'], COALESCE(eligibility->'excludes', '[]'::jsonb) || '["{Signal}"]'::jsonb, true)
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
                     WHERE e <> '"{Signal}"'::jsonb))
                WHERE code IN ({Codes})
                  AND jsonb_typeof(eligibility->'excludes') = 'array'
                  AND eligibility->'excludes' ? '{Signal}';
                """);
    }
}
