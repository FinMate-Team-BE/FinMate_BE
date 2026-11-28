using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.DataRequests;

/// <summary>Một yêu cầu như khách thấy: không người phụ trách, không lịch sử nội bộ, không mốc tiếp nhận.</summary>
public sealed record CustomerDataRequestDto(Guid Id, string Type, string Status, string? Outcome, DateTimeOffset ReceivedAt, DateTimeOffset CompleteDueAt, DateTimeOffset? CompletedAt);

/// <summary>Phase 98 (D17): <c>GET /users/me/data-requests</c>. Chỉ dòng của chính người gọi (id từ JWT). Không phụ thuộc cờ <c>features.support</c>.</summary>
public sealed class CustomerDataRequestService(IDataSubjectRequestRepository requests)
{
    public async Task<IReadOnlyList<CustomerDataRequestDto>> ListAsync(Guid userId, CancellationToken ct = default)
        => (await requests.ListForCustomerAsync(userId, ct))
            .Select(r => new CustomerDataRequestDto(r.Id, DataRequestNames.Of(r.Type), DataRequestNames.Of(r.Status),
                r.Outcome is { } outcome ? DataRequestNames.Of(outcome) : null, r.ReceivedAt, r.CompleteDueAt, r.CompletedAt))
            .ToList();
}
