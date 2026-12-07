using System.Security.Claims;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Notifications.Commands;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;

namespace FinMate.API.Controllers;

[ApiController]
[Route("api/v1/notifications")]
[Authorize]
public class NotificationsController : ControllerBase
{
    // Danh sách đổi hiếm (admin sửa tay) mà mọi máy hỏi mỗi lần mở app: nhớ vài phút để không dồn xuống AI Service.
    private static readonly TimeSpan FilterCacheTtl = TimeSpan.FromMinutes(5);
    private const string FilterCacheKey = "notification-filter-markers";

    private readonly IAnalyzeNotificationCommandHandler _analyzeHandler;
    private readonly IAIServiceClient _aiService;
    private readonly IMemoryCache _cache;

    public NotificationsController(IAnalyzeNotificationCommandHandler analyzeHandler, IAIServiceClient aiService, IMemoryCache cache)
    {
        _analyzeHandler = analyzeHandler;
        _aiService = aiService;
        _cache = cache;
    }

    /// <summary>
    /// Dấu hiệu để app lọc thông báo trên máy trước khi gửi (đề tài: "lọc và phân loại ngay trên máy"). Cùng nguồn với phân loại ở server nên admin sửa một chỗ.
    /// Chỉ là chữ khớp chuỗi con, không có dữ liệu người dùng. AI Service lỗi thì 503: app giữ danh sách cũ, chưa có thì gửi hết như trước.
    /// </summary>
    [HttpGet("filter-vocabulary")]
    public async Task<IActionResult> FilterVocabulary(CancellationToken ct)
    {
        var markers = await _cache.GetOrCreateAsync(FilterCacheKey, entry =>
        {
            entry.AbsoluteExpirationRelativeToNow = FilterCacheTtl;
            return _aiService.GetNotificationFilterAsync(ct);
        });
        return Ok(ApiResponse<NotificationFilterMarkers>.Ok(markers!));
    }

    private Guid CurrentUserId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpPost("analyze")]
    public async Task<IActionResult> Analyze([FromBody] AnalyzeNotificationRequest request, CancellationToken ct)
    {
        var result = await _analyzeHandler.HandleAsync(
            new AnalyzeNotificationCommand(
                CurrentUserId,
                request.PackageName,
                request.NotificationTitle,
                request.NotificationBody,
                request.ReceivedAt),
            ct);
        return Ok(ApiResponse<NotificationAnalysisResultDto>.Ok(result));
    }
}

public record AnalyzeNotificationRequest(
    string PackageName,
    string? NotificationTitle,
    string NotificationBody,
    DateTimeOffset ReceivedAt);
