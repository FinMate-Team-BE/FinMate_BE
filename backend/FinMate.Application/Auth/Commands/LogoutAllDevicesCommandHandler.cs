using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.Auth.Commands;

public class LogoutAllDevicesCommandHandler : ILogoutAllDevicesCommandHandler
{
    private readonly IRefreshTokenRepository _refreshTokenRepository;
    private readonly IAuditLogService _auditLogService;
    private readonly IAccessTokenRevocationStore? _revocation;

    public LogoutAllDevicesCommandHandler(
        IRefreshTokenRepository refreshTokenRepository,
        IAuditLogService auditLogService,
        IAccessTokenRevocationStore? revocation = null)
    {
        _revocation = revocation;
        _refreshTokenRepository = refreshTokenRepository;
        _auditLogService = auditLogService;
    }

    public async Task HandleAsync(LogoutAllDevicesCommand command, CancellationToken ct = default)
    {
        // "Mọi thiết bị" gồm cả access token đang sống trên các máy đó, không chỉ quyền gia hạn.
        await _refreshTokenRepository.RevokeAllForUserAsync(command.UserId, ct);
        if (_revocation is not null)
        {
            await _revocation.RevokeAllAsync(command.UserId, ct);
        }
        await _auditLogService.LogAsync(AuditEvents.LogoutAllDevices, command.UserId, ct: ct);
    }
}
