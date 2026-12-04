using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Enums;

namespace FinMate.Application.Groups.Bills;

/// <summary>
/// Số liệu thẻ tổng của màn Nhóm, cộng qua mọi nhóm người dùng đang tham gia.
/// <c>TotalSpentCents</c>: tổng chi của các nhóm trong tháng, chỉ cộng các nhóm người xem có <c>ViewOverview</c> (review độc lập PR #60, P1-1: nhóm
/// bị thu quyền bị bỏ khỏi tổng này thay vì làm cả trang 403; phần của chính mình và số mình nợ vẫn cộng, vì đó là số của riêng họ). <c>MyShareDueCents</c>: tổng phần của CHÍNH MÌNH trong các hóa đơn chia của tháng.
/// <c>MyPayableCents</c>: tổng số mình đang nợ lúc này (cộng dồn, không theo tháng); null khi chưa nhóm nào có hóa đơn hay khoản trả nợ.
/// <c>ClosingDate</c>: ngày chốt sổ gần nhất sắp tới trong các nhóm (giờ Việt Nam); null khi không có nhóm.
/// </summary>
public sealed record MyGroupSummaryDto(
    int Year,
    int Month,
    long TotalSpentCents,
    int ActiveGroupCount,
    long MyShareDueCents,
    long? MyPayableCents,
    DateOnly? ClosingDate);

public interface IGroupSummaryService
{
    Task<MyGroupSummaryDto> GetAsync(Guid userId, int? year, int? month, CancellationToken ct = default);
}

public class GroupSummaryService : IGroupSummaryService
{
    private readonly IGroupRepository _groups;
    private readonly IGroupBillRepository _bills;
    private readonly IGroupReportService _reports;

    public GroupSummaryService(IGroupRepository groups, IGroupBillRepository bills, IGroupReportService reports)
    {
        _groups = groups;
        _bills = bills;
        _reports = reports;
    }

    public async Task<MyGroupSummaryDto> GetAsync(Guid userId, int? year, int? month, CancellationToken ct = default)
    {
        var (currentYear, currentMonth) = VietnamTime.YearMonthOf(DateTimeOffset.UtcNow);
        var y = year ?? currentYear;
        var m = month ?? currentMonth;
        var (start, end) = VietnamTime.MonthRange(y, m);
        var today = VietnamTime.Today();

        long spent = 0, share = 0, payable = 0;
        var usesDebt = false;
        DateOnly? closing = null;
        var memberships = await _groups.ListForUserAsync(userId, ct);

        foreach (var g in memberships)
        {
            var permissions = GroupPermissions.Effective(g.Member.Role, g.Group.TransactionVisibility, g.Member.PermissionsGranted, g.Member.PermissionsRevoked);
            if (permissions.HasFlag(GroupPermission.ViewOverview))
            {
                spent += await MonthlySpentOrZeroAsync(g.Group.Id, userId, y, m, ct);
            }

            share += await _bills.SumUserShareAsync(g.Group.Id, userId, start, end, ct);

            var rows = await _bills.LoadDebtRowsAsync(g.Group.Id, ct);
            if (rows.Bills.Count > 0 || rows.Settlements.Count > 0)
            {
                usesDebt = true;
                payable += Math.Max(0, -GroupDebtMath.Net(rows.Bills, rows.Settlements).GetValueOrDefault(userId));
            }

            var next = NextClosing(g.Group.ClosingDay, today);
            closing = closing is null || next < closing ? next : closing;
        }

        return new MyGroupSummaryDto(y, m, spent, memberships.Count, share, usesDebt ? payable : null, closing);
    }

    /// <summary>
    /// Review lượt 2 PR #60 (F5): <c>GetMonthlyAsync</c> kiểm quyền lại từ DB, nên một nhóm vừa đổi giữa lúc đọc danh sách và lúc gọi (bị thu
    /// <c>ViewOverview</c>: 403; vừa rời hoặc nhóm vừa bị xoá: 404) vẫn có thể ném. Bỏ riêng nhóm đó khỏi tổng thay vì làm cả trang lỗi.
    /// </summary>
    private async Task<long> MonthlySpentOrZeroAsync(Guid groupId, Guid userId, int year, int month, CancellationToken ct)
    {
        try
        {
            return (await _reports.GetMonthlyAsync(groupId, userId, year, month, ct)).TotalSpentCents;
        }
        catch (Exception ex) when (ex is ForbiddenException or NotFoundException)
        {
            return 0;
        }
    }

    /// <summary>Ngày chốt sổ gần nhất không trước hôm nay: ngày <paramref name="closingDay"/> của tháng này, hoặc cuối tháng khi null; qua rồi thì sang tháng sau.</summary>
    internal static DateOnly NextClosing(int? closingDay, DateOnly today)
    {
        var thisMonth = Pick(today.Year, today.Month, closingDay);
        if (thisMonth >= today)
        {
            return thisMonth;
        }

        var next = today.AddMonths(1);
        return Pick(next.Year, next.Month, closingDay);
    }

    private static DateOnly Pick(int year, int month, int? closingDay)
        => new(year, month, Math.Min(closingDay ?? DateTime.DaysInMonth(year, month), DateTime.DaysInMonth(year, month)));
}
