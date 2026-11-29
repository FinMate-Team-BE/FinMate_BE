namespace FinMate.Domain.Entities;

/// <summary>
/// Người dùng đã xác nhận danh sách từng nhóm chi của BR-SAFE là đầy đủ (BR-SAFE-09). Chưa có dòng = chưa xác nhận nhóm nào.
/// "Tôi không có" chính là xác nhận khi nhóm chưa có dữ liệu, nên dữ liệu thêm sau vẫn được trừ ngay.
/// </summary>
public class UserCostDeclaration
{
    public Guid UserId { get; set; }
    public bool DebtConfirmed { get; set; }
    public bool FixedConfirmed { get; set; }
    public bool IrregularConfirmed { get; set; }
    public bool SavingConfirmed { get; set; }

    /// <summary>Số muốn để dành mỗi tháng; chỉ dùng khi không có mục tiêu và phương pháp không có tỷ lệ (BR-SAFE-07).</summary>
    public long? SavingAmountCents { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }
}
