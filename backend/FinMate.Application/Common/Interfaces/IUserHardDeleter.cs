using FinMate.Domain.Entities;

namespace FinMate.Application.Common.Interfaces;

/// <summary>Xoá cứng một người dùng. Chỉ <c>DataDeletionJob</c> gọi, khi tới lịch xoá của yêu cầu (Phase 98: lịch theo cấu hình <c>dataRequests</c>).</summary>
public interface IUserHardDeleter
{
    Task HardDeleteAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// D7: xoá cứng người yêu cầu, đánh dấu yêu cầu <c>processed</c> và đóng dòng sổ (<c>completed</c>) trong <b>một</b> DB transaction.
    /// False (không xoá gì) khi yêu cầu không còn <c>pending</c>, ví dụ vừa bị huỷ sau khi job đọc danh sách.
    /// </summary>
    Task<bool> ProcessDeletionAsync(DataDeletionRequest request, DateTimeOffset now, CancellationToken ct = default);
}
