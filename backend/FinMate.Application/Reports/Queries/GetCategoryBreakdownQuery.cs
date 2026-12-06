namespace FinMate.Application.Reports.Queries;

/// <param name="Type">"expense" (mặc định, giữ nguyên hợp đồng cũ) hoặc "income" — F2 tab "Thu nhập".</param>
/// <param name="GroupByParent">true: danh mục con được cộng vào nhóm cha (một dòng cho cả nhóm). Mặc định false = từng danh mục như cũ.</param>
public record GetCategoryBreakdownQuery(Guid UserId, int? Year, int? Month, string Type = "expense", bool GroupByParent = false);
