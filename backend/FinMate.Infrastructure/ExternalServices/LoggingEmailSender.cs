using FinMate.Application.Common.Interfaces;
using Microsoft.Extensions.Logging;

namespace FinMate.Infrastructure.ExternalServices;

/// <summary>
/// Bản dùng khi chưa cấu hình Brevo: in email ra log thay vì gửi đi.
///
/// Chỉ ở Development mới in cả nội dung: không có nó thì máy dev và bộ test không có cách nào lấy được mã OTP để đi tiếp.
/// Ngoài Development (review PR #48, TP5) lớp này vẫn được dùng khi key Brevo bị xoá hoặc chưa đặt người gửi, nên nó KHÔNG in nội dung
/// hay địa chỉ (nội dung có mã đặt lại mật khẩu, mã 2FA nội bộ), chỉ ghi loại email ở mức Warning và trả false để nơi gọi biết là chưa gửi.
/// </summary>
public class LoggingEmailSender : IEmailSender
{
    private readonly ILogger<LoggingEmailSender> _logger;
    private readonly bool _development;

    public LoggingEmailSender(ILogger<LoggingEmailSender> logger, Microsoft.Extensions.Hosting.IHostEnvironment? environment = null)
    {
        _logger = logger;
        _development = environment is null || Microsoft.Extensions.Hosting.HostEnvironmentEnvExtensions.IsDevelopment(environment);
    }

    public Task<bool> SendAsync(
        string toEmail, string subject, string body, CancellationToken ct = default)
    {
        if (!_development)
        {
            // Phase 106 (G5): không ghi tiêu đề, nội dung hay người nhận. Tiêu đề từng mang tên nhóm của lời mời, và tiêu đề thư sự cố là
            // dữ liệu động; IEmailSender không có "loại thư" riêng, nên chỉ ghi một câu cố định đủ để biết vì sao không ai nhận được thư.
            _logger.LogWarning("Email not sent, no email provider is configured");
            return Task.FromResult(false);
        }

        _logger.LogInformation(
            "Would send email to {ToEmail} — {Subject}\n{Body}", toEmail, subject, body);
        return Task.FromResult(true);
    }
}
