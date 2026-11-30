namespace FinMate.Application.Auth.Otp;

/// <param name="Code">Mã 6 chữ số dạng rõ — chỉ tồn tại đủ lâu để gửi đi, không bao giờ lưu.</param>
public record OtpIssueResult(bool Issued, string? Code);

public interface IOtpService
{
    /// <summary>
    /// Sinh mã mới cho email + mục đích. Trả <c>Issued = false</c> khi vừa xin cách đây chưa
    /// lâu — giới hạn theo EMAIL, vì hạn mức theo IP không chặn được việc nhắm vào một hộp thư
    /// cụ thể, mà mỗi lần gửi vừa tốn tiền vừa là rác trong hộp thư người khác.
    /// </summary>
    Task<OtpIssueResult> IssueAsync(string email, OtpPurpose purpose, CancellationToken ct = default);

    /// <summary>
    /// Kiểm mã. Đúng thì mã bị HUỶ ngay (dùng một lần). Sai quá số lần cho phép thì mã cũng bị
    /// huỷ — không thì 10⁶ khả năng sẽ bị dò cạn bằng cách thử mãi.
    /// </summary>
    Task<OtpVerifyResult> VerifyAsync(
        string email, OtpPurpose purpose, string code, CancellationToken ct = default);

    /// <summary>Bỏ thời gian chờ gửi lại, khi mã vừa phát hành không gửi được và người dùng không nhận được gì.</summary>
    Task ClearCooldownAsync(string email, OtpPurpose purpose, CancellationToken ct = default);
}

public enum OtpVerifyResult
{
    Valid,

    /// <summary>Sai, hết hạn, đã dùng, hoặc chưa từng gửi — gộp làm một có chủ ý.</summary>
    Invalid,

    TooManyAttempts,

    /// <summary>Review PR #48 (TP3): email + mục đích này đã sai quá hạn mức trong giờ hoặc trong ngày; không kiểm mã nào tới hết cửa sổ, kể cả mã đúng.</summary>
    Locked,
}

/// <summary>Hạn mức lượt nhập sai theo email + mục đích, cộng dồn qua mọi lần xin mã (review PR #48, TP3). Mặc định 10/giờ, 20/ngày.</summary>
public sealed record OtpLimits(int FailedPerHour = 10, int FailedPerDay = 20);
