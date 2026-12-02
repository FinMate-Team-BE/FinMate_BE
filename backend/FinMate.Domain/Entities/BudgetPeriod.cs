namespace FinMate.Domain.Entities;

public class BudgetPeriod
{
    public Guid Id { get; set; }
    public Guid BudgetId { get; set; }

    public DateTimeOffset PeriodStart { get; set; }
    public DateTimeOffset PeriodEnd { get; set; }

    /// <summary>Snapshot của Budget.LimitCents lúc period được tạo — đổi limit không làm sai lịch sử.</summary>
    public long LimitCents { get; set; }

    public long SpentCents { get; set; }

    /// <summary>
    /// Chi ròng CHƯA chặn của kỳ (review 2026-12-01, G10), chỉ biết khi kỳ đã được tính lại từ giao dịch (<c>RecomputeAsync</c>, mọi thao tác có dính
    /// hoàn tiền). Null = chưa biết: kỳ được cộng dồn từ 0 (có thể tạo lười cho một tháng cũ), nên giữ cách cũ là chặn ở 0 sau mỗi delta.
    /// </summary>
    public long? NetSpentCents { get; set; }

    /// <summary>Cộng một delta chi tiêu. Đã biết chi ròng thì cộng vào đó rồi chặn; chưa biết thì chặn ngay như trước.</summary>
    public void AddSpend(long deltaCents)
    {
        if (NetSpentCents is { } net)
        {
            SetNetSpend(net + deltaCents);
            return;
        }

        SpentCents = Math.Max(0, SpentCents + deltaCents);
    }

    /// <summary>
    /// Chi ròng vừa tính lại từ giao dịch: nhớ nó, và hiển thị phần chặn ở 0 (BR-RF-06). MỌI chỗ tính lại một kỳ từ giao dịch (tính lại khi có hoàn,
    /// tạo kỳ giữa tháng, xoá cứng một thành viên) phải đi qua đây hoặc <see cref="Displayed"/>, với tổng THÔ chưa chặn (Greptile PR #55).
    /// </summary>
    public void SetNetSpend(long netCents)
    {
        NetSpentCents = netCents;
        SpentCents = Displayed(netCents);
    }

    /// <summary>Số chi hiển thị của một chi ròng: chặn dưới ở 0. Dùng cho lệnh UPDATE hàng loạt không nạp entity (xoá cứng).</summary>
    public static long Displayed(long netCents) => Math.Max(0, netCents);

    // 3 mức cảnh báo theo Core Flow 3 (ARCHITECTURE.md §0 quyết định #2). Mỗi mức là một dấu
    // vết riêng vì mỗi mức chỉ được bắn đúng 1 lần trong 1 chu kỳ. Đặt tên theo MỨC chứ không theo
    // phần trăm: T1 và T2 do người dùng chỉnh (mặc định 70 và 90), chỉ mức "vượt hạn mức" cố định ở 100%.
    public DateTimeOffset? AlertT1SentAt { get; set; }
    public DateTimeOffset? AlertT2SentAt { get; set; }
    public DateTimeOffset? AlertOverSentAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }

    public Budget? Budget { get; set; }
}
