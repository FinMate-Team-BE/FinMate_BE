using FinMate.Application.Auth.GoogleOAuth;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace FinMate.API.Authorization;

/// <summary>
/// Review PR #48 (G3): đường Google qua trình duyệt trả 404 khi <c>GOOGLE_WEB_FLOW_ENABLED</c> tắt (mặc định), kể cả khi đã có client secret.
/// Chạy trước mọi filter khác (kể cả kiểm body) để endpoint tắt trông như không tồn tại.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
public sealed class RequireGoogleWebFlowAttribute : ActionFilterAttribute
{
    public RequireGoogleWebFlowAttribute()
    {
        Order = int.MinValue;
    }

    public override void OnActionExecuting(ActionExecutingContext context)
    {
        if (!context.HttpContext.RequestServices.GetRequiredService<GoogleOAuthOptions>().WebFlowEnabled)
        {
            context.Result = new NotFoundResult();
        }
    }
}
