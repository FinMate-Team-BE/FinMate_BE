using System.Security.Cryptography;
using System.Text;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Application.Auth.Otp;

public class OtpService : IOtpService
{
    /// <summary>Đủ ngắn để gõ tay, đủ dài để không đoán trúng trong 5 lần thử.</summary>
    private const int CodeDigits = 6;

    /// <summary>
    /// Ngắn có chủ ý: đây mới là thứ bảo vệ thật, không phải phép băm. Xem ghi chú ở
    /// <see cref="Hash"/>.
    /// </summary>
    private static readonly TimeSpan Ttl = TimeSpan.FromMinutes(10);

    private static readonly TimeSpan ResendCooldown = TimeSpan.FromSeconds(60);

    private const int MaxAttempts = 5;

    private static readonly TimeSpan HourWindow = TimeSpan.FromHours(1);
    private static readonly TimeSpan DayWindow = TimeSpan.FromDays(1);

    private readonly ICacheService _cache;
    private readonly OtpLimits _limits;
    private readonly IUserRepository? _users;
    private readonly IEmailSender? _email;
    private readonly TimeProvider _clock;

    public OtpService(ICacheService cache, OtpLimits? limits = null, IUserRepository? users = null, IEmailSender? email = null, TimeProvider? clock = null)
    {
        _cache = cache;
        _limits = limits ?? new OtpLimits();
        _users = users;
        _email = email;
        _clock = clock ?? TimeProvider.System;
    }

    /// <param name="CodeId">Mỗi lần phát một id mới: khoá "còn sống" và bộ đếm lượt của mã gắn với id này, nên mã cũ chết hẳn khi có mã mới.</param>
    private sealed record StoredOtp(string CodeHash, DateTimeOffset IssuedAt, string CodeId);

    /// <summary>
    /// Khoá băm từ email chứ không dùng email thô: khoá Redis lọt vào log hay màn hình giám
    /// sát là lộ luôn danh sách ai đang đăng ký.
    /// </summary>
    private static string Scope(string email, OtpPurpose purpose)
        => $"{purpose}:{Hash(email.Trim().ToLowerInvariant())}";

    private static string Key(string email, OtpPurpose purpose) => $"otp:{Scope(email, purpose)}";

    private static string CooldownKey(string email, OtpPurpose purpose) => $"otp-cooldown:{Scope(email, purpose)}";

    /// <summary>Chuỗi thô, tiêu thụ bằng GETDEL: trong nhiều lượt đúng cùng lúc chỉ một lượt lấy được.</summary>
    private static string LiveKey(string email, OtpPurpose purpose, string codeId) => $"otp-live:{Scope(email, purpose)}:{codeId}";

    private static string AttemptsKey(string email, OtpPurpose purpose, string codeId) => $"otp-attempts:{Scope(email, purpose)}:{codeId}";

    private static string HourBudgetKey(string email, OtpPurpose purpose) => $"otp-fail-h:{Scope(email, purpose)}";

    private static string DayBudgetKey(string email, OtpPurpose purpose) => $"otp-fail-d:{Scope(email, purpose)}";

    private static string LockNoticeKey(string email, OtpPurpose purpose) => $"otp-lock-notice:{Scope(email, purpose)}";

    /// <summary>
    /// SHA-256, KHÔNG phải BCrypt. Nói thẳng: mã 6 chữ số chỉ có 10⁶ khả năng nên ai cầm được
    /// dump Redis sẽ dò ngược trong vài giây dù băm bằng gì. Băm ở đây chỉ để mã không nằm
    /// nguyên dạng trong dump hay log — thứ bảo vệ thật là TTL 10 phút, giới hạn lượt thử theo mã
    /// và theo email, và dùng một lần là huỷ. Dùng BCrypt chỉ làm mỗi lần kiểm chậm đi mà không đổi được điều đó.
    /// </summary>
    private static string Hash(string value)
        => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(value)));

    public async Task<OtpIssueResult> IssueAsync(
        string email, OtpPurpose purpose, CancellationToken ct = default)
    {
        var cooldownKey = CooldownKey(email, purpose);
        if (await _cache.GetAsync<string>(cooldownKey, ct) is not null)
        {
            return new OtpIssueResult(Issued: false, Code: null);
        }

        // RandomNumberGenerator chứ không phải Random: mã đoán được là mã vô dụng.
        var code = RandomNumberGenerator.GetInt32(0, (int)Math.Pow(10, CodeDigits))
            .ToString($"D{CodeDigits}");
        var codeId = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

        // Bản ghi chỉ ghi MỘT lần, ở đây (review PR #48, G6/G7): ghi lại khi đoán sai từng làm mã đã dùng sống lại và kéo dài hạn mã.
        await _cache.SetIfNotExistsAsync(LiveKey(email, purpose, codeId), "1", Ttl, ct);
        await _cache.SetAsync(Key(email, purpose), new StoredOtp(Hash(code), _clock.GetUtcNow(), codeId), Ttl, ct);

        await _cache.SetAsync(cooldownKey, "1", ResendCooldown, ct);

        return new OtpIssueResult(Issued: true, Code: code);
    }

    public Task ClearCooldownAsync(string email, OtpPurpose purpose, CancellationToken ct = default)
        => _cache.RemoveAsync(CooldownKey(email, purpose), ct);

    public async Task<OtpVerifyResult> VerifyAsync(
        string email, OtpPurpose purpose, string code, CancellationToken ct = default)
    {
        var key = Key(email, purpose);
        var stored = await _cache.GetAsync<StoredOtp>(key, ct);

        // Không phân biệt "chưa từng gửi", "đã hết hạn" hay "đã dùng": nói ra là cho biết email nào vừa xin mã.
        // Hạn tính từ lúc phát (G7), không tin TTL của khoá.
        if (stored is null || stored.IssuedAt + Ttl <= _clock.GetUtcNow())
        {
            return OtpVerifyResult.Invalid;
        }

        // Mọi bộ đếm tăng TRƯỚC khi so mã và bằng INCR nguyên tử (G5): đọc-sửa-ghi để cả loạt lượt song song cùng thấy "0 lần sai".
        // Hạn mức theo email + mục đích cộng dồn qua mọi lần xin mã (TP3): xin mã mới không đặt lại nó.
        var hourly = await _cache.IncrementAsync(HourBudgetKey(email, purpose), 1, HourWindow, ct);
        var daily = await _cache.IncrementAsync(DayBudgetKey(email, purpose), 1, DayWindow, ct);
        if (hourly > _limits.FailedPerHour || daily > _limits.FailedPerDay)
        {
            await NotifyLockedOnceAsync(email, purpose, ct);
            return OtpVerifyResult.Locked;
        }

        var attempts = await _cache.IncrementAsync(AttemptsKey(email, purpose, stored.CodeId), 1, Ttl, ct);
        if (attempts > MaxAttempts)
        {
            await _cache.RemoveAsync(key, ct);
            return OtpVerifyResult.TooManyAttempts;
        }

        // So sánh theo thời gian hằng định. Rò rỉ qua thời gian trên một mã 6 chữ số sống 10
        // phút gần như không khai thác được, nhưng đây là giá 0 đồng.
        if (!CryptographicOperations.FixedTimeEquals(
                Encoding.UTF8.GetBytes(Hash(code)), Encoding.UTF8.GetBytes(stored.CodeHash)))
        {
            return OtpVerifyResult.Invalid;
        }

        // Dùng một lần (G6): GETDEL nên trong nhiều lượt đúng cùng lúc chỉ một lượt nhận được.
        if (await _cache.GetDeleteAsync(LiveKey(email, purpose, stored.CodeId), ct) is null)
        {
            return OtpVerifyResult.Invalid;
        }

        await _cache.RemoveAsync(key, ct);

        // Lượt đúng không phải lượt sai: trả lại phần vừa tính trước khi so.
        await _cache.IncrementAsync(HourBudgetKey(email, purpose), -1, HourWindow, ct);
        await _cache.IncrementAsync(DayBudgetKey(email, purpose), -1, DayWindow, ct);
        return OtpVerifyResult.Valid;
    }

    /// <summary>Báo chủ tài khoản tối đa một lần mỗi ngày cho mỗi email + mục đích; địa chỉ không có tài khoản thì không gửi gì (không biến FinMate thành máy gửi thư rác).</summary>
    private async Task NotifyLockedOnceAsync(string email, OtpPurpose purpose, CancellationToken ct)
    {
        if (_email is null || _users is null)
        {
            return;
        }

        if (!await _cache.SetIfNotExistsAsync(LockNoticeKey(email, purpose), "1", DayWindow, ct))
        {
            return;
        }

        if (!await _users.ExistsByEmailAsync(email.Trim(), ct))
        {
            return;
        }

        // Kết quả gửi bị bỏ qua: việc khoá đã có hiệu lực, email chỉ để chủ tài khoản biết.
        var (subject, body) = OtpMessages.OtpLocked();
        await _email.SendAsync(email.Trim(), subject, body, ct);
    }
}
