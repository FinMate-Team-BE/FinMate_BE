using FinMate.Domain.Enums;

namespace FinMate.Application.Ops;

/// <summary>Việc một tài khoản nội bộ được làm trên web vận hành. Ma trận đầy đủ nằm ở <c>docs/ops-api.md</c>.</summary>
[Flags]
public enum OpsCapability
{
    None = 0,
    HandleTickets = 1 << 0,

    /// <summary>Xin và xem dữ liệu của khách. Có quyền này vẫn phải được chính khách đồng ý theo từng ca, kể cả Admin.</summary>
    AccessCustomerData = 1 << 1,
    CreateDraftTransactions = 1 << 2,
    EmergencyLock = 1 << 3,
    ProposeApprovals = 1 << 4,
    ManageTickets = 1 << 5,
    DecideApprovals = 1 << 6,
    ViewDashboard = 1 << 7,
    ManageCannedReplies = 1 << 8,
    ViewOpsAudit = 1 << 9,
    ViewAiStats = 1 << 10,
    ManageSystem = 1 << 11,
    ViewMonitoring = 1 << 12,
    ManageIncidents = 1 << 13,

    // Bit 14 (ModerateCommunity) và 15 (MuteCommunityAuthors) đã dùng cho Cộng đồng, gỡ 2026-12-09. Bit 14–15 còn trong role_permissions
    // tới lần lưu quyền có thay đổi đầu tiên của vai trò đó, sau đó tự mất (vô hại; trong lúc còn, Clean lọc bỏ khi đọc). Không dùng lại hai bit này:
    // dùng lại thì vai trò chưa lưu lại quyền sẽ âm thầm có quyền mới.

    /// <summary>Thêm, sửa, xóa gói đăng ký, đặt giá và chọn chức năng của gói; xem đơn mua.</summary>
    ManageSubscriptionPlans = 1 << 16,

    /// <summary>Soạn bản nháp Điều khoản và Chính sách quyền riêng tư, xem lịch sử phiên bản. Xuất bản cần <see cref="ManageSystem"/> (chỉ Admin).</summary>
    ManageLegalDocuments = 1 << 17,

    /// <summary>Xem chỉ số sản phẩm tổng hợp (<c>/ops/kpi/*</c>): đăng ký, giao dịch, thông báo, thuê bao, doanh thu. Không phải <see cref="ViewDashboard"/> (dashboard ticket).</summary>
    ViewProductKpi = 1 << 18,

    /// <summary>Phase 95 (B′): thêm, sửa, ẩn danh mục hệ thống, thương hiệu và từ khoá phân loại qua <c>/ops/catalog</c>. Không xoá, không đổi slug, không tắt danh mục được bảo vệ.</summary>
    MaintainCatalog = 1 << 19,

    /// <summary>Phase 95 (A): soạn bản nháp tham số dự báo (<c>forecast</c> + <c>limits</c>) và gửi duyệt.</summary>
    DraftForecastConfig = 1 << 20,

    /// <summary>Phase 95 (A): duyệt hoặc từ chối bản nháp tham số dự báo của người khác.</summary>
    ApproveForecastConfig = 1 << 21,

    /// <summary>Phase 95: duyệt, từ chối, gỡ giả định kinh tế và tài liệu tri thức của người khác (đọc từ DB, ngoài policy theo vai trò). Cần có <see cref="ManageAgentContent"/>.</summary>
    ApproveAgentContent = 1 << 22,

    /// <summary>Phase 98: xem hàng chờ yêu cầu dữ liệu cá nhân, nhận việc, tiếp nhận, đóng loại <c>other</c>, tạo yêu cầu thay khách. Không xem dữ liệu tài chính, không tạo hay tải gói thay khách.</summary>
    HandleDataRequests = 1 << 23,

    /// <summary>Phase 98: phân công lại yêu cầu dữ liệu cá nhân và nhận email quá hạn.</summary>
    ViewDataRequestCompliance = 1 << 24,

    /// <summary>Xem, soạn bản nháp kho tri thức và giả định kinh tế của agent, đánh dấu câu hỏi chưa trả lời được. Duyệt và gỡ cần <see cref="ApproveAgentContent"/>. Bit 25 vì 18-24 main đã dùng.</summary>
    ManageAgentContent = 1 << 25,
}

public static class OpsPermissions
{
    private const OpsCapability StaffCapabilities =
        OpsCapability.HandleTickets
        | OpsCapability.AccessCustomerData
        | OpsCapability.CreateDraftTransactions
        | OpsCapability.EmergencyLock
        | OpsCapability.ProposeApprovals
        | OpsCapability.MaintainCatalog
        | OpsCapability.DraftForecastConfig
        | OpsCapability.HandleDataRequests
        | OpsCapability.ManageAgentContent;

    private const OpsCapability ManagerCapabilities =
        StaffCapabilities
        | OpsCapability.ManageTickets
        | OpsCapability.DecideApprovals
        | OpsCapability.ViewDashboard
        | OpsCapability.ManageCannedReplies
        | OpsCapability.ViewOpsAudit
        | OpsCapability.ViewAiStats
        | OpsCapability.ViewMonitoring
        | OpsCapability.ManageIncidents
        | OpsCapability.ManageSubscriptionPlans
        | OpsCapability.ManageLegalDocuments
        | OpsCapability.ViewProductKpi
        | OpsCapability.ApproveForecastConfig
        | OpsCapability.ApproveAgentContent
        | OpsCapability.ViewDataRequestCompliance;

    public static OpsCapability For(UserRole role) => role switch
    {
        UserRole.Admin => ManagerCapabilities | OpsCapability.ManageSystem,
        UserRole.OpsManager => ManagerCapabilities,
        UserRole.Staff => StaffCapabilities,
        _ => OpsCapability.None,
    };

    /// <summary>Tên từng quyền cho web dựng menu.</summary>
    public static IReadOnlyList<string> Names(OpsCapability capabilities)
        => Enum.GetValues<OpsCapability>()
            .Where(c => c != OpsCapability.None && capabilities.HasFlag(c))
            .Select(c => c.ToString())
            .ToList();
}
