using FinMate.Application.Common.Models;
using FinMate.Application.DataRequests;
using Microsoft.AspNetCore.Mvc;

namespace FinMate.API.Controllers.Ops;

/// <summary>
/// Hàng chờ yêu cầu dữ liệu cá nhân (Phase 98). Quyền <c>HandleDataRequests</c> / <c>ViewDataRequestCompliance</c> kiểm ở service (đọc DB);
/// 2FA nội bộ do policy của <see cref="OpsControllerBase"/>. Không có endpoint xoá dòng, sửa hạn, xoá sớm hay tạo/tải gói thay khách.
/// </summary>
[Route("api/v1/ops/data-requests")]
public class OpsDataRequestsController : OpsControllerBase
{
    private readonly IOpsDataRequestService _service;

    public OpsDataRequestsController(IOpsDataRequestService service)
    {
        _service = service;
    }

    /// <summary><c>status</c>: <c>open</c> (mặc định) | <c>closed</c> | <c>all</c>; <c>type</c>; <c>assignee</c>: <c>me</c> | <c>none</c> | id; <c>due</c>: <c>overdue</c> | <c>dueSoon</c>.</summary>
    [HttpGet]
    public async Task<IActionResult> List([FromQuery] string? status, [FromQuery] string? type, [FromQuery] string? assignee, [FromQuery] string? due,
        [FromQuery] string? cursor, [FromQuery] int? limit, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestPageDto>.Ok(await _service.ListAsync(CurrentActorId, new OpsDataRequestListQuery(status, type, assignee, due, cursor, limit), ct)));

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> Get(Guid id, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.GetAsync(CurrentActorId, id, ct)));

    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateOpsDataRequest request, CancellationToken ct)
        => StatusCode(StatusCodes.Status201Created, ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.CreateAsync(CurrentActorId, request, CurrentIpAddress, ct)));

    /// <summary>S7: khớp email chính xác, có audit, giới hạn số lần mỗi giờ.</summary>
    [HttpPost("lookup-customer")]
    public async Task<IActionResult> LookupCustomer([FromBody] LookupCustomerRequest request, CancellationToken ct)
        => Ok(ApiResponse<DataRequestCustomerLookupDto>.Ok(await _service.LookupCustomerAsync(CurrentActorId, request.Email, CurrentIpAddress, ct)));

    [HttpPost("{id:guid}/claim")]
    public async Task<IActionResult> Claim(Guid id, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.ClaimAsync(CurrentActorId, id, CurrentIpAddress, ct)));

    [HttpPost("{id:guid}/assign")]
    public async Task<IActionResult> Assign(Guid id, [FromBody] AssignDataRequestRequest request, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.AssignAsync(CurrentActorId, id, request.AssigneeUserId, CurrentIpAddress, ct)));

    [HttpPost("{id:guid}/acknowledge")]
    public async Task<IActionResult> Acknowledge(Guid id, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.AcknowledgeAsync(CurrentActorId, id, CurrentIpAddress, ct)));

    [HttpPost("{id:guid}/type")]
    public async Task<IActionResult> ChangeType(Guid id, [FromBody] ChangeDataRequestTypeRequest request, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.ChangeTypeAsync(CurrentActorId, id, request.Type, CurrentIpAddress, ct)));

    [HttpPost("{id:guid}/complete")]
    public async Task<IActionResult> Complete(Guid id, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.CompleteAsync(CurrentActorId, id, CurrentIpAddress, ct)));

    [HttpPost("{id:guid}/reject")]
    public async Task<IActionResult> Reject(Guid id, [FromBody] RejectDataRequestRequest request, CancellationToken ct)
        => Ok(ApiResponse<OpsDataRequestDetailDto>.Ok(await _service.RejectAsync(CurrentActorId, id, request.Outcome, CurrentIpAddress, ct)));
}

public sealed record LookupCustomerRequest(string? Email);
public sealed record AssignDataRequestRequest(Guid AssigneeUserId);
public sealed record ChangeDataRequestTypeRequest(string? Type);
public sealed record RejectDataRequestRequest(string? Outcome);
