using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.DataRequests;

/// <summary>
/// S7: mỗi nhân viên tra khách bằng email tối đa <c>dataRequests.customerLookupsPerHour</c> lần trong 60 phút trượt (đếm cả lần không thấy).
/// Cùng cách với <c>CsvExportRateLimiter</c>: danh sách thời điểm trong cache, đọc-sửa-ghi không khoá.
/// </summary>
public sealed class DataRequestLookupRateLimiter(ICacheService cache, TimeProvider clock)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(1);

    public async Task EnsureAllowedAndRecordAsync(Guid actorId, int perHour, CancellationToken ct = default)
    {
        var now = clock.GetUtcNow();
        var since = (now - Window).ToUnixTimeMilliseconds();
        var recent = ((await cache.GetAsync<long[]>(Key(actorId), ct)) ?? []).Where(t => t > since).ToList();
        if (recent.Count >= perHour)
        {
            throw new TooManyRequestsException(DataRequestErrorCodes.LookupRateLimited,
                "Bạn đã tra cứu khách quá nhiều lần trong một giờ. Vui lòng thử lại sau.", DateTimeOffset.FromUnixTimeMilliseconds(recent.Min()) + Window);
        }

        recent.Add(now.ToUnixTimeMilliseconds());
        await cache.SetAsync(Key(actorId), recent.ToArray(), Window, ct);
    }

    private static string Key(Guid actorId) => $"data-request-lookup:{actorId:N}";
}
