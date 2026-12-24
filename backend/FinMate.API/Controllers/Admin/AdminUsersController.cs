using FinMate.Application.Admin.Commands;
using FinMate.Application.Admin.Queries;
using FinMate.Application.Common.Models;
using FinMate.Application.Ops;
using FinMate.Domain.Enums;
using Microsoft.AspNetCore.Mvc;

namespace FinMate.API.Controllers.Admin;

[Route("api/v1/admin/users")]
public class AdminUsersController : AdminControllerBase
{
    private readonly IGetAdminUserListQueryHandler _listHandler;
    private readonly IGetAdminUserDetailQueryHandler _detailHandler;
    private readonly ISetUserLockCommandHandler _lockHandler;
    private readonly ISetUserRoleCommandHandler _roleHandler;
    private readonly ICreateAdminUserCommandHandler _createHandler;
    private readonly IOpsAccessService _access;

    public AdminUsersController(
        IGetAdminUserListQueryHandler listHandler,
        IGetAdminUserDetailQueryHandler detailHandler,
        ISetUserLockCommandHandler lockHandler,
        ISetUserRoleCommandHandler roleHandler,
        ICreateAdminUserCommandHandler createHandler,
        IOpsAccessService access)
    {
        _access = access;
        _listHandler = listHandler;
        _detailHandler = detailHandler;
        _lockHandler = lockHandler;
        _roleHandler = roleHandler;
        _createHandler = createHandler;
    }

    [HttpGet]
    public async Task<IActionResult> GetList(
        [FromQuery] string? search,
        [FromQuery] UserRole? role,
        [FromQuery] bool? isLocked,
        [FromQuery] bool includeDeleted,
        [FromQuery] string? cursor,
        [FromQuery] int limit,
        [FromQuery] bool internalOnly,
        CancellationToken ct)
    {
        var result = await _listHandler.HandleAsync(
            new GetAdminUserListQuery(search, role, isLocked, includeDeleted, cursor, limit, internalOnly), ct);

        return Ok(ApiResponse<IReadOnlyList<AdminUserDto>>.Ok(
            result.Items, new ApiMeta(result.NextCursor)));
    }

    /// <summary>
    /// Admin tạo tài khoản, ví dụ cho một Nhân viên hoặc Quản lý. Không nhận mật khẩu: người được mời tự đặt bằng "Quên mật khẩu" (email mời hướng dẫn).
    /// </summary>
    [HttpPost]
    public async Task<IActionResult> Create([FromBody] CreateAdminUserRequest request, CancellationToken ct)
    {
        var result = await _createHandler.HandleAsync(
            new CreateAdminUserCommand(CurrentAdminId, request.Email, request.DisplayName, request.Role, request.Reason, CurrentIpAddress), ct);

        return StatusCode(StatusCodes.Status201Created, ApiResponse<CreateAdminUserResult>.Ok(result));
    }

    [HttpGet("{id:guid}")]
    public async Task<IActionResult> GetDetail(Guid id, CancellationToken ct)
    {
        var user = await _detailHandler.HandleAsync(new GetAdminUserDetailQuery(id), ct);
        return Ok(ApiResponse<AdminUserDto>.Ok(user));
    }

    /// <summary>
    /// Nhận TRẠNG THÁI mong muốn thay vì cặp lock/unlock, đúng ví dụ ở CONVENTIONS.md §1.1 —
    /// gọi lại nhiều lần cho cùng kết quả.
    /// </summary>
    [HttpPatch("{id:guid}/lock")]
    public async Task<IActionResult> SetLock(
        Guid id, [FromBody] SetUserLockRequest request, CancellationToken ct)
    {
        // Review PR #48 (TP4): token còn ghi Admin tới 15 phút sau khi bị hạ quyền hoặc khoá; đọc lại người làm từ DB. Không đặt trong handler
        // vì khoá khẩn cấp và duyệt mở khoá của Ops dùng chung handler và đã tự kiểm quyền của họ.
        await _access.RequireAsync(CurrentAdminId, OpsCapability.ManageSystem, ct);

        var user = await _lockHandler.HandleAsync(
            new SetUserLockCommand(CurrentAdminId, id, request.IsLocked, request.Reason, CurrentIpAddress), ct);

        return Ok(ApiResponse<AdminUserDto>.Ok(user));
    }

    /// <summary>
    /// Nhận VAI TRÒ mong muốn, không phải lệnh thăng/hạ — cùng hình dạng với <c>/lock</c>.
    ///
    /// Trước endpoint này, đường duy nhất tạo admin là biến môi trường <c>ADMIN_SEED_*</c> đọc
    /// lúc khởi động, nên thêm một admin nghĩa là sửa env và khởi động lại cả service.
    /// </summary>
    [HttpPatch("{id:guid}/role")]
    public async Task<IActionResult> SetRole(
        Guid id, [FromBody] SetUserRoleRequest request, CancellationToken ct)
    {
        var user = await _roleHandler.HandleAsync(
            new SetUserRoleCommand(CurrentAdminId, id, request.Role, request.Reason, CurrentIpAddress), ct);

        return Ok(ApiResponse<AdminUserDto>.Ok(user));
    }
}

public record SetUserLockRequest(bool IsLocked, string? Reason);
public record SetUserRoleRequest(UserRole Role, string? Reason);
public record CreateAdminUserRequest(string Email, string DisplayName, UserRole Role, string? Reason);
