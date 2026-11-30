using System.Security.Claims;
using FinMate.API.Controllers;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Models;
using FinMate.Application.Subscriptions;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace FinMate.API.Authorization;

/// <summary>
/// Chặn endpoint theo gói. Giữ một lượt trước khi chạy và trả lại nếu action lỗi, để lỗi AI hay OCR không ăn lượt của khách.
/// Giữ trước chứ không đếm sau, vì đếm sau thì nhiều request song song cùng lọt qua khi chỉ còn một lượt.
/// <para>
/// <see cref="TurnInHandler"/> (chat, voice): hết lượt không trả lỗi ngay mà giao cho handler qua <see cref="FeatureTurn"/>; handler trả giao dịch đã lưu (gửi
/// lại) mà không cần lượt, còn muốn gọi STT / AI thì phải có lượt. Khi xong, lượt chưa tiêu được trả lại (Greptile PR #47: chỉ một lần tra quyết định).
/// </para>
/// </summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class RequireSubscriptionFeatureAttribute : Attribute, IAsyncActionFilter
{
    private const int FirstErrorStatus = 400;

    public RequireSubscriptionFeatureAttribute(string feature)
    {
        Feature = feature;
    }

    public string Feature { get; }

    /// <summary>Handler tự quyết lượt qua <see cref="FeatureTurn"/> (chat / voice có <c>clientRequestId</c>). Endpoint khác giữ cách cũ: hết lượt là 422 ngay.</summary>
    public bool TurnInHandler { get; init; }

    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        var http = context.HttpContext;
        var entitlements = http.RequestServices.GetRequiredService<ISubscriptionEntitlementService>();
        var userId = Guid.Parse(http.User.FindFirstValue(ClaimTypes.NameIdentifier)!);

        if (TurnInHandler)
        {
            await RunWithTurnAsync(http.RequestServices.GetRequiredService<FeatureTurn>(), entitlements, userId, next, http.RequestAborted);
            return;
        }

        var reservation = await entitlements.ReserveAsync(userId, Feature, http.RequestAborted);
        var executed = await next();

        if (reservation is not null && !Delivered(executed))
        {
            // Không dùng RequestAborted: request bị hủy cũng phải trả lại lượt.
            await entitlements.ReleaseAsync(reservation, CancellationToken.None);
        }
    }

    private async Task RunWithTurnAsync(FeatureTurn turn, ISubscriptionEntitlementService entitlements, Guid userId, ActionExecutionDelegate next, CancellationToken ct)
    {
        try
        {
            if (await entitlements.ReserveAsync(userId, Feature, ct) is { } reservation)
            {
                turn.Hold(() => entitlements.ReleaseAsync(reservation, CancellationToken.None));
            }
        }
        catch (BusinessRuleException ex) when (ex.ErrorCode == SubscriptionErrorCodes.LimitReached)
        {
            turn.MarkNone();
        }

        try
        {
            await next();
        }
        finally
        {
            // Trả giao dịch cũ, hoặc lỗi / huỷ trước lúc gọi STT / AI → trả lại lượt. Đã gọi STT / AI → giữ.
            await turn.ReleaseUnspentAsync();
        }
    }

    /// <summary>Ảnh không đọc được vẫn trả 200 kèm kết quả rỗng; khách không nhận được gì nên không tính lượt.</summary>
    private static bool Delivered(ActionExecutedContext executed)
    {
        if (executed.Exception is not null || executed.Result is IStatusCodeActionResult { StatusCode: >= FirstErrorStatus })
        {
            return false;
        }

        return executed.Result is not ObjectResult { Value: ApiResponse<ScannedReceiptDto> { Data: { AmountCents: null, Orders: null } } };
    }
}
