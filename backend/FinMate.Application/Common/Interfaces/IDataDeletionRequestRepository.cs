using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.Common.Interfaces;

/// <param name="Email">Của người dùng đã soft delete — nạp kèm bằng join bỏ query filter.</param>
public record DataDeletionRequestRow(
    DataDeletionRequest Request,
    string Email,
    string DisplayName);

public record DataDeletionRequestListFilter(
    DataDeletionStatus? Status,
    string? Cursor,
    int Limit,
    string? Search = null);   // khớp email hoặc tên của người yêu cầu

public record DataDeletionRequestListResult(
    IReadOnlyList<DataDeletionRequestRow> Items,
    string? NextCursor);

public interface IDataDeletionRequestRepository
{
    /// <summary>Chỉ thêm vào DbContext; người gọi lưu một lần cùng dòng sổ và <c>users.deleted_at</c> (Phase 98, S3).</summary>
    void Add(DataDeletionRequest request);
    Task<List<DataDeletionRequest>> GetDueAsync(DateTimeOffset asOf, CancellationToken ct = default);

    /// <summary>Phase 98: đọc lại từ DB (không qua bộ theo dõi) yêu cầu còn <c>pending</c> không, ngay trước khi job gọi sang ai-service.</summary>
    Task<bool> IsPendingAsync(Guid id, CancellationToken ct = default);

    /// <summary>Phase 98 (D15): số yêu cầu còn <c>pending</c> có lịch xoá trước <paramref name="before"/>, kèm lịch sớm nhất.</summary>
    Task<(int Count, DateTimeOffset? Earliest)> CountPendingScheduledBeforeAsync(DateTimeOffset before, CancellationToken ct = default);

    Task<DataDeletionRequest?> GetByIdAsync(Guid id, CancellationToken ct = default);
    Task<DataDeletionRequest?> GetPendingForUserAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Hàng đợi cho màn hình giám sát. Trả kèm email/tên vì nếu không, danh sách chỉ là một
    /// đống GUID và admin không đối chiếu nổi với người vừa gọi lên hỗ trợ.
    /// </summary>
    Task<DataDeletionRequestListResult> GetPageAsync(
        DataDeletionRequestListFilter filter, CancellationToken ct = default);

    Task SaveChangesAsync(CancellationToken ct = default);
}
