using FinMate.Application.Budgets;
using FinMate.Application.Common;
using FinMate.Application.Reports;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace FinMate.Infrastructure.Persistence.Repositories;

public class ReportRepository : IReportRepository
{
    private readonly FinMateDbContext _context;

    public ReportRepository(FinMateDbContext context)
    {
        _context = context;
    }

    public Task<DailySummary?> GetDailySummaryAsync(Guid userId, DateOnly date, CancellationToken ct = default)
        => _context.DailySummaries.FirstOrDefaultAsync(s => s.UserId == userId && s.SummaryDate == date, ct);

    public Task<List<DailySummary>> GetDailySummariesAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
        => _context.DailySummaries
            .Where(s => s.UserId == userId && s.SummaryDate >= from && s.SummaryDate <= to)
            .OrderBy(s => s.SummaryDate)
            .ToListAsync(ct);

    /// <summary>
    /// Một câu INSERT … ON CONFLICT DO UPDATE trên <c>uq_daily_summaries_user_date</c> (ultrareview PR #55, F4): hai lần chốt cùng (user, ngày) đua
    /// nhau thì lần sau cập nhật dòng của lần trước, không bao giờ ném 23505. Không qua change tracker, nên không để lại entity hỏng nào.
    /// </summary>
    public async Task UpsertDailySummaryAsync(DailySummary summary, CancellationToken ct = default)
    {
        await _context.Database.ExecuteSqlInterpolatedAsync($"""
            INSERT INTO daily_summaries (id, user_id, summary_date, total_spent_cents, total_income_cents, total_refunded_cents, transaction_count,
                                         top_category_id, top_category_spent_cents, cash_flow_net_cents, loan_outflow_cents, loan_inflow_cents,
                                         group_fund_outflow_cents, group_fund_inflow_cents, reversal_net_cents, created_at, updated_at)
            VALUES ({summary.Id}, {summary.UserId}, {summary.SummaryDate}, {summary.TotalSpentCents}, {summary.TotalIncomeCents}, {summary.TotalRefundedCents},
                    {summary.TransactionCount}, {summary.TopCategoryId}, {summary.TopCategorySpentCents}, {summary.CashFlowNetCents}, {summary.LoanOutflowCents},
                    {summary.LoanInflowCents}, {summary.GroupFundOutflowCents}, {summary.GroupFundInflowCents}, {summary.ReversalNetCents},
                    {summary.CreatedAt}, {summary.UpdatedAt})
            ON CONFLICT (user_id, summary_date) DO UPDATE SET
                total_spent_cents = EXCLUDED.total_spent_cents, total_income_cents = EXCLUDED.total_income_cents,
                total_refunded_cents = EXCLUDED.total_refunded_cents, transaction_count = EXCLUDED.transaction_count,
                top_category_id = EXCLUDED.top_category_id, top_category_spent_cents = EXCLUDED.top_category_spent_cents,
                cash_flow_net_cents = EXCLUDED.cash_flow_net_cents, loan_outflow_cents = EXCLUDED.loan_outflow_cents,
                loan_inflow_cents = EXCLUDED.loan_inflow_cents, group_fund_outflow_cents = EXCLUDED.group_fund_outflow_cents,
                group_fund_inflow_cents = EXCLUDED.group_fund_inflow_cents, reversal_net_cents = EXCLUDED.reversal_net_cents,
                updated_at = EXCLUDED.updated_at
            """, ct);
    }

    public async Task<List<DailySpendPoint>> GetDailySpendAsync(
        Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default, Guid? financialAccountId = null, bool includeCashFlowOnlyDays = false)
    {
        var (start, end) = VietnamTime.DayRange(from, to);

        // Gom theo ngày giờ VN phải làm trong bộ nhớ: biểu thức cắt ngày theo offset +07
        // không dịch được sang SQL đáng tin cậy qua EF/Npgsql. Chỉ kéo về 3 cột cần dùng và
        // khoảng thời gian luôn bị chặn (vài tháng của MỘT user), nên chi phí không đáng kể.
        // Phase 90 (Q16): kéo CẢ giao dịch cho vay/mượn và giao dịch mà ví đang xem là ví đích; CashFlowCalculator tách chi tiêu thật (loại loan,
        // như trước) khỏi dòng tiền. Issue D (2026-11-13): financialAccountId null = mọi ví.
        var transactions = await _context.Transactions
            .AsNoTracking()
            .Include(t => t.Category)
            .Where(t => t.UserId == userId
                && t.Status == TransactionStatus.Confirmed
                && t.TransactedAt >= start
                && t.TransactedAt < end
                && (financialAccountId == null || t.FinancialAccountId == financialAccountId || t.CounterAccountId == financialAccountId))
            .ToListAsync(ct);

        // Hoàn tiền / đảo giao dịch (Phase 81) theo NetFlow; cho vay/mượn, quỹ, chuyển ví, cặp đảo vào dòng tiền (Phase 90). Tác động số dư qua
        // TransferLegs (CashFlowRow.From), chỗ duy nhất đọc hướng quỹ.
        return CashFlowCalculator.ByDay(transactions.Select(CashFlowRow.From), financialAccountId, includeCashFlowOnlyDays);
    }

    public async Task<List<CategorySpend>> GetCategorySpendAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = VietnamTime.DayRange(from, to);

        // Cùng định nghĩa với ngân sách (BudgetSpendScope): chi − hoàn theo danh mục (khoản hoàn mang danh mục của khoản gốc), bỏ cặp đảo và
        // cho vay/mượn. Dòng ròng ≤ 0 CÒN ĐƯỢC TRẢ VỀ: người gọi gom theo cha trước rồi mới bỏ dòng ≤ 0 (review PR #64, P2-6), vì hoàn tiền
        // ở con phải trừ vào cha. Ai không gom thì phải tự lọc SpentCents > 0.
        var rows = await _context.Transactions
            .Where(BudgetSpendScope.Personal(userId, null, start, end))
            .Where(BudgetSpendScope.Counts)
            .GroupBy(t => new { t.CategoryId, Name = t.Category!.Name, Slug = t.Category!.Slug })
            .Select(g => new CategorySpend(
                g.Key.CategoryId,
                g.Key.Name,
                g.Key.Slug,
                g.Sum(t => t.TransactionType == TransactionType.Debit ? t.AmountCents : -t.AmountCents),
                g.Count(t => t.TransactionType == TransactionType.Debit)))
            .ToListAsync(ct);

        return rows.OrderByDescending(r => r.SpentCents).ToList();
    }

    public async Task<List<CategorySpend>> GetCategoryIncomeAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = VietnamTime.DayRange(from, to);

        // Thu theo danh mục: khoản thu THẬT (Credit đã xác nhận, chưa bị đảo, không phải hoàn tiền và không phải cho vay/mượn). Không dùng
        // BudgetSpendScope.Counts vì nó chỉ đếm CHI (và hoàn) cho ngân sách, nên tab Thu luôn rỗng. Hoàn tiền không bao giờ là thu nhập (Phase 81).
        var rows = await _context.Transactions
            .Where(BudgetSpendScope.Personal(userId, null, start, end))
            .Where(LoanExclusion.NotLoan)
            .Where(t => t.Status == TransactionStatus.Confirmed
                && t.TransactionType == TransactionType.Credit
                && t.Relation == null
                && !t.IsReversed)
            .GroupBy(t => new { t.CategoryId, Name = t.Category!.Name, Slug = t.Category!.Slug })
            .Select(g => new CategorySpend(
                g.Key.CategoryId,
                g.Key.Name,
                g.Key.Slug,
                g.Sum(t => t.AmountCents),
                g.Count()))
            .ToListAsync(ct);

        return rows.Where(r => r.SpentCents > 0).OrderByDescending(r => r.SpentCents).ToList();
    }

    public async Task<long> GetCrossPeriodRefundsAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = VietnamTime.DayRange(from, to);
        return await _context.Transactions
            .Where(BudgetSpendScope.Personal(userId, null, start, end))
            .Where(BudgetSpendScope.Counts)
            .Where(t => t.Relation == TransactionRelation.Refund
                && t.RelatedTransaction != null
                && (t.RelatedTransaction.TransactedAt < start || t.RelatedTransaction.TransactedAt >= end))
            .SumAsync(t => t.AmountCents, ct);
    }

    public Task<List<Guid>> GetUserIdsWithActivityAsync(DateOnly date, CancellationToken ct = default)
    {
        var (start, end) = VietnamTime.DayRange(date);

        return _context.Transactions
            .Where(t => t.Status == TransactionStatus.Confirmed && t.TransactedAt >= start && t.TransactedAt < end)
            .Select(t => t.UserId)
            .Distinct()
            .ToListAsync(ct);
    }

    public Task<List<Guid>> GetUserIdsWithRecentActivityAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = VietnamTime.DayRange(from, to);

        return _context.Transactions
            .Where(t => t.Status == TransactionStatus.Confirmed && t.TransactedAt >= start && t.TransactedAt < end)
            .Select(t => t.UserId)
            .Distinct()
            .ToListAsync(ct);
    }

    public Task<List<SpendingInsight>> GetInsightsAsync(Guid userId, bool unreadOnly, int limit, CancellationToken ct = default)
    {
        var query = _context.SpendingInsights.Include(i => i.Category).Where(i => i.UserId == userId);

        if (unreadOnly)
        {
            query = query.Where(i => !i.IsRead);
        }

        return query.OrderByDescending(i => i.CreatedAt).Take(limit).ToListAsync(ct);
    }

    public Task<SpendingInsight?> GetInsightAsync(Guid id, Guid userId, CancellationToken ct = default)
        => _context.SpendingInsights
            .Include(i => i.Category)
            .FirstOrDefaultAsync(i => i.Id == id && i.UserId == userId, ct);

    public Task<bool> InsightExistsAsync(Guid userId, InsightType type, Guid? categoryId, DateOnly periodStart, CancellationToken ct = default)
        => _context.SpendingInsights.AnyAsync(
            i => i.UserId == userId
                && i.InsightType == type
                && i.CategoryId == categoryId
                && i.PeriodStart == periodStart,
            ct);

    public async Task AddInsightAsync(SpendingInsight insight, CancellationToken ct = default)
    {
        _context.SpendingInsights.Add(insight);
        await _context.SaveChangesAsync(ct);
    }

    public async Task UpdateInsightAsync(SpendingInsight insight, CancellationToken ct = default)
    {
        _context.SpendingInsights.Update(insight);
        await _context.SaveChangesAsync(ct);
    }

    public Task<List<Transaction>> GetConfirmedDebitsAsync(Guid userId, DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        var (start, end) = VietnamTime.DayRange(from, to);

        return _context.Transactions
            .Include(t => t.Category)
            .Where(LoanExclusion.NotLoan)
            .Where(t => t.UserId == userId
                && t.Status == TransactionStatus.Confirmed
                && t.TransactionType == TransactionType.Debit
                && !t.IsReversed
                && t.TransactedAt >= start
                && t.TransactedAt < end
                // Khoản đã được hoàn 100% không phải chi tiêu thật (Phase 81, BR-RF-07).
                && (_context.Transactions
                    .Where(r => r.RelatedTransactionId == t.Id && r.Status == TransactionStatus.Confirmed && r.Relation != null)
                    .Sum(r => (long?)r.AmountCents) ?? 0) < t.AmountCents)
            .OrderBy(t => t.TransactedAt)
            .ToListAsync(ct);
    }
}
