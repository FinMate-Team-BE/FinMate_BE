using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace FinMate.API.Configuration;

/// <summary>
/// Dựng <see cref="ForwardedHeadersOptions"/> từ biến <c>TRUSTED_PROXIES</c>.
///
/// Đứng sau reverse proxy thì <c>RemoteIpAddress</c> là IP của PROXY, không phải của người
/// dùng — mà rate limiter phân vùng theo IP khi chưa đăng nhập, nên cả hệ thống sẽ dùng chung
/// một ngăn 10 lần/phút ở màn đăng nhập.
///
/// Bẫy: gọi <c>UseForwardedHeaders</c> trần thì ASP.NET chỉ tin proxy loopback, nên sau một
/// proxy thật nó LẶNG LẼ không làm gì. Còn tin mọi header là để client tự bịa IP và thoát rate
/// limit. Nên phải khai báo tin ai, và không khai thì không bật.
///
/// Bẫy thứ hai (review PR #48, G8, ghim bằng <c>ForwardedHeadersBehaviourTests</c>): khi CẢ HAI danh sách <c>KnownProxies</c> và
/// <c>KnownNetworks</c> rỗng, middleware KHÔNG kiểm proxy nào, tức là tin mọi nơi gửi. Vì vậy khai báo không còn IP nào hợp lệ thì
/// trả null (không bật), không bao giờ trả options với hai danh sách rỗng.
/// </summary>
public static class TrustedProxies
{
    public const string TrustAll = "*";

    /// <summary>Null nghĩa là KHÔNG bật — khi biến để trống hoặc không còn IP nào hợp lệ.</summary>
    /// <param name="warn">Nhận một câu cảnh báo khi có giá trị bị bỏ qua (Program ghi ra log lúc khởi động).</param>
    public static ForwardedHeadersOptions? BuildOptions(string? configured, Action<string>? warn = null)
    {
        if (string.IsNullOrWhiteSpace(configured))
        {
            return null;
        }

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        };

        // Danh sách mặc định chỉ có loopback; xoá rồi mới nạp danh sách thật.
        options.KnownNetworks.Clear();
        options.KnownProxies.Clear();

        if (configured.Trim() == TrustAll)
        {
            // Tin mọi forwarder. Một số nền tảng (Render, Fly, Cloud Run) bắt buộc phải thế vì
            // IP proxy của họ không cố định.
            //
            // Nói rõ "tin tất cả" bằng hai dải /0 thay vì dựa vào việc để trống hai danh sách.
            //
            // ĐÁNH ĐỔI: ForwardLimit mặc định là 1 nên chỉ giá trị CUỐI của X-Forwarded-For được đọc. Proxy nối IP thật vào cuối thì
            // client không giả được; nhưng nếu backend nhận kết nối thẳng không qua proxy, hoặc nền tảng chuyển nguyên header của client,
            // thì client tự đặt được giá trị cuối và thoát hạn mức theo IP. Chỉ dùng khi backend chỉ nghe sau proxy.
            options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.Any, 0));
            options.KnownNetworks.Add(new Microsoft.AspNetCore.HttpOverrides.IPNetwork(IPAddress.IPv6Any, 0));
            return options;
        }

        var skipped = 0;
        foreach (var proxy in configured.Split(
            ',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (IPAddress.TryParse(proxy, out var address))
            {
                options.KnownProxies.Add(address);
            }
            else
            {
                skipped++;
            }
        }

        if (options.KnownProxies.Count == 0)
        {
            // Hai danh sách rỗng là tin mọi nơi gửi: tắt hẳn thay vì mở toang.
            warn?.Invoke($"TRUSTED_PROXIES has no valid IP address ({skipped} value(s) skipped); forwarded headers stay disabled.");
            return null;
        }

        if (skipped > 0)
        {
            // Một IP gõ sai không đáng để cả dịch vụ không khởi động được: proxy đó đơn giản là không được tin.
            warn?.Invoke($"TRUSTED_PROXIES: {skipped} value(s) are not IP addresses and were skipped.");
        }

        return options;
    }
}
