using FinMate.Application.Auth.Otp;
using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Caching;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Auth;

/// <summary>
/// Mã 6 chữ số chỉ có 10⁶ khả năng, nên thứ bảo vệ thật không phải phép băm mà là: TTL ngắn,
/// giới hạn số lần thử, và dùng một lần là huỷ. Mỗi test dưới đây ghim một trong ba thứ đó.
/// </summary>
public class OtpServiceTests
{
    /// <summary>Đồng hồ chỉnh tay, để kiểm hạn mã mà không phải chờ.</summary>
    private sealed class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    /// <summary>Bản trong bộ nhớ của chính hệ thống (cùng ngữ nghĩa nguyên tử với Redis), để test song song có nghĩa.</summary>
    private readonly InMemoryCacheService _cache = new();
    private readonly TestClock _clock = new();
    private readonly Mock<IUserRepository> _users = new();
    private readonly Mock<IEmailSender> _email = new();
    private readonly OtpService _service;

    private const string Email = "nguoi.dung@finmate.test";

    public OtpServiceTests()
    {
        _users.Setup(u => u.ExistsByEmailAsync(Email, It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _email.Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        _service = new OtpService(_cache, new OtpLimits(FailedPerHour: 10, FailedPerDay: 20), _users.Object, _email.Object, _clock);
    }

    private async Task<string> IssueAsync(OtpPurpose purpose = OtpPurpose.VerifyEmail)
    {
        await _service.ClearCooldownAsync(Email, purpose);
        var issued = await _service.IssueAsync(Email, purpose);
        issued.Issued.Should().BeTrue();
        return issued.Code!;
    }

    [Fact]
    public async Task ACorrectCodeIsAccepted()
    {
        var code = await IssueAsync();

        (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, code))
            .Should().Be(OtpVerifyResult.Valid);
    }

    [Fact]
    public async Task TheCodeIsSixDigits()
    {
        var code = await IssueAsync();

        code.Should().MatchRegex(@"^\d{6}$");
        var stored = await _cache.GetAsync<object>("otp:VerifyEmail:" + Sha256(Email));
        stored.Should().NotBeNull();
        var storedJson = System.Text.Json.JsonSerializer.SerializeToElement(stored);
        storedJson.GetProperty("CodeHash").GetString().Should().Be(Sha256(code));
        storedJson.EnumerateObject().Should().NotContain(p => p.Name == "Code");
    }

    [Fact]
    public async Task ACodeWorksOnlyOnce()
    {
        // Không huỷ sau khi dùng thì mã còn sống tới hết TTL, và ai đọc được nó — qua log,
        // qua màn hình người dùng — vẫn dùng lại được.
        var code = await IssueAsync();

        await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, code);

        (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, code))
            .Should().Be(OtpVerifyResult.Invalid);
    }

    [Fact]
    public async Task GuessingIsCutOffAfterFiveTries()
    {
        var code = await IssueAsync();

        for (var i = 0; i < 5; i++)
        {
            (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, WrongGuess(code)))
                .Should().Be(OtpVerifyResult.Invalid);
        }

        (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, WrongGuess(code)))
            .Should().Be(OtpVerifyResult.TooManyAttempts);

        // Và mã thật cũng chết theo — nếu không, kẻ dò chỉ cần xin mã mới rồi dò tiếp trên mã cũ.
        (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, code))
            .Should().Be(OtpVerifyResult.Invalid);
    }

    [Fact]
    public async Task ACodeForOnePurposeDoesNotWorkForAnother()
    {
        // Thiếu tách biệt thì mã xin được qua "gửi lại mã xác minh" sẽ đặt lại được mật khẩu.
        var code = await IssueAsync(OtpPurpose.VerifyEmail);

        (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, code))
            .Should().Be(OtpVerifyResult.Invalid);
    }

    [Fact]
    public async Task ACodeForOneEmailDoesNotWorkForAnother()
    {
        var code = await IssueAsync();

        (await _service.VerifyAsync("nguoi.khac@finmate.test", OtpPurpose.VerifyEmail, code))
            .Should().Be(OtpVerifyResult.Invalid);
    }

    [Fact]
    public async Task VerifyingWithoutEverAskingIsJustInvalid()
    {
        (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, "123456"))
            .Should().Be(OtpVerifyResult.Invalid);
    }

    [Fact]
    public async Task AskingAgainImmediatelyIsRefused()
    {
        // Hạn mức theo IP không chặn được việc nhắm vào MỘT hộp thư cụ thể, mà mỗi lần gửi vừa
        // tốn tiền vừa là rác trong hộp thư người khác.
        await _service.IssueAsync(Email, OtpPurpose.VerifyEmail);

        var second = await _service.IssueAsync(Email, OtpPurpose.VerifyEmail);

        second.Issued.Should().BeFalse();
        second.Code.Should().BeNull();
    }

    [Fact]
    public async Task TheCooldownIsPerPurpose()
    {
        await _service.IssueAsync(Email, OtpPurpose.VerifyEmail);

        // Vừa xin mã xác minh không được chặn mất đường quên mật khẩu — hai việc khác nhau.
        (await _service.IssueAsync(Email, OtpPurpose.ResetPassword)).Issued.Should().BeTrue();
    }


    // ------------------------------------------------ review PR #48: G5, G6, G7, TP3

    private static string WrongGuess(string code) => ((int.Parse(code) + 1) % 1_000_000).ToString("D6");

    /// <summary>Bọc cache thật để đếm số lượt được đem ra so: một lượt chỉ được so khi bộ đếm lượt của mã trả về ≤ 5.</summary>
    private sealed class ComparisonCountingCache(InMemoryCacheService inner) : ICacheService
    {
        private int _compared;

        public int Compared => _compared;

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => inner.GetAsync<T>(key, ct);

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) => inner.SetAsync(key, value, ttl, ct);

        public Task RemoveAsync(string key, CancellationToken ct = default) => inner.RemoveAsync(key, ct);

        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => inner.SetIfNotExistsAsync(key, value, ttl, ct);

        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => inner.GetDeleteAsync(key, ct);

        public async Task<long> IncrementAsync(string key, long delta, TimeSpan ttl, CancellationToken ct = default)
        {
            var value = await inner.IncrementAsync(key, delta, ttl, ct);
            if (key.StartsWith("otp-attempts:", StringComparison.Ordinal) && value <= 5)
            {
                Interlocked.Increment(ref _compared);
            }

            return value;
        }
    }

    [Fact]
    public async Task FiftyParallelWrongGuessesAreComparedAtMostFiveTimes()
    {
        // G5: đọc-sửa-ghi để mọi lượt song song cùng thấy "0 lần sai", nên mỗi lượt của bộ đếm cho đoán cả loạt mã.
        var cache = new ComparisonCountingCache(new InMemoryCacheService());
        var service = new OtpService(cache, new OtpLimits(FailedPerHour: 1000, FailedPerDay: 1000), clock: _clock);
        var code = (await service.IssueAsync(Email, OtpPurpose.ResetPassword)).Code!;
        var wrong = WrongGuess(code);

        var results = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => Task.Run(() => service.VerifyAsync(Email, OtpPurpose.ResetPassword, wrong))));

        cache.Compared.Should().BeLessOrEqualTo(5, "chỉ năm lượt được đem ra so với mã, dù không có hạn mức theo email chặn trước");
        results.Should().NotContain(OtpVerifyResult.Valid);
        (await service.VerifyAsync(Email, OtpPurpose.ResetPassword, code)).Should().NotBe(OtpVerifyResult.Valid,
            "mã đã bị huỷ sau khi hết lượt");
    }

    [Fact]
    public async Task AskingForANewCodeDoesNotResetTheWrongGuessBudget()
    {
        // TP3: mỗi 60 giây xin mã mới từng cho thêm năm lượt đoán, không có trần.
        for (var round = 0; round < 2; round++)
        {
            var code = await IssueAsync(OtpPurpose.ResetPassword);
            for (var i = 0; i < 5; i++)
            {
                (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(code))).Should().Be(OtpVerifyResult.Invalid);
            }
        }

        var last = await IssueAsync(OtpPurpose.ResetPassword);

        (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, last)).Should().Be(OtpVerifyResult.Locked,
            "mười lượt sai trong một giờ khoá việc kiểm mã của email này, kể cả mã đúng");
    }

    [Fact]
    public async Task TheDailyBudgetHoldsAcrossHours()
    {
        for (var hour = 0; hour < 2; hour++)
        {
            for (var round = 0; round < 2; round++)
            {
                var code = await IssueAsync(OtpPurpose.ResetPassword);
                for (var i = 0; i < 5; i++)
                {
                    (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(code))).Should().Be(OtpVerifyResult.Invalid);
                }
            }

            await _cache.RemoveAsync("otp-fail-h:ResetPassword:" + Sha256(Email));   // giờ mới
        }

        var last = await IssueAsync(OtpPurpose.ResetPassword);
        (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, last)).Should().Be(OtpVerifyResult.Locked);
    }

    [Fact]
    public async Task ACorrectCodeDoesNotCountAsAWrongGuess()
    {
        var first = await IssueAsync(OtpPurpose.ResetPassword);
        for (var i = 0; i < 4; i++)
        {
            await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(first));
        }

        var second = await IssueAsync(OtpPurpose.ResetPassword);
        for (var i = 0; i < 5; i++)
        {
            await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(second));
        }

        var third = await IssueAsync(OtpPurpose.ResetPassword);
        (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, third)).Should().Be(OtpVerifyResult.Valid);
        var fourth = await IssueAsync(OtpPurpose.ResetPassword);
        (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, fourth)).Should().Be(OtpVerifyResult.Valid,
            "chín lượt sai cộng các lượt đúng vẫn dưới hạn mười lượt sai");
    }

    [Fact]
    public async Task TheBudgetIsPerPurpose()
    {
        for (var round = 0; round < 2; round++)
        {
            var code = await IssueAsync(OtpPurpose.ResetPassword);
            for (var i = 0; i < 5; i++)
            {
                await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(code));
            }
        }

        var verify = await IssueAsync(OtpPurpose.VerifyEmail);
        (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, verify)).Should().Be(OtpVerifyResult.Valid);
    }

    [Fact]
    public async Task TheOwnerIsToldAboutTheLockAtMostOncePerDay()
    {
        for (var round = 0; round < 3; round++)
        {
            var code = await IssueAsync(OtpPurpose.ResetPassword);
            for (var i = 0; i < 5; i++)
            {
                await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(code));
            }
        }

        _email.Verify(e => e.SendAsync(Email, It.IsAny<string>(), It.Is<string>(b => !System.Text.RegularExpressions.Regex.IsMatch(b, @"\d{6}")),
            It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task NoLockEmailGoesToAnAddressWithoutAnAccount()
    {
        const string stranger = "khong.co.tai.khoan@finmate.test";
        _users.Setup(u => u.ExistsByEmailAsync(stranger, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        for (var round = 0; round < 3; round++)
        {
            await _service.ClearCooldownAsync(stranger, OtpPurpose.ResetPassword);
            var code = (await _service.IssueAsync(stranger, OtpPurpose.ResetPassword)).Code!;
            for (var i = 0; i < 5; i++)
            {
                await _service.VerifyAsync(stranger, OtpPurpose.ResetPassword, WrongGuess(code));
            }
        }

        _email.Verify(e => e.SendAsync(stranger, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task TheSameCodeUsedTwiceInParallelIsAcceptedOnce()
    {
        // G6: hai lượt đúng cùng đọc trước khi một bên xoá, nên cả hai cùng hợp lệ.
        var code = await IssueAsync(OtpPurpose.ResetPassword);

        var results = await Task.WhenAll(Enumerable.Range(0, 20)
            .Select(_ => Task.Run(() => _service.VerifyAsync(Email, OtpPurpose.ResetPassword, code))));

        results.Count(r => r == OtpVerifyResult.Valid).Should().Be(1);
    }

    [Fact]
    public async Task AWrongGuessRacingTheRightOneCannotBringTheCodeBack()
    {
        // G6: lượt sai ghi lại bản ghi sau khi lượt đúng đã xoá, nên mã đã dùng sống lại.
        var code = await IssueAsync(OtpPurpose.ResetPassword);

        await Task.WhenAll(
            Task.Run(() => _service.VerifyAsync(Email, OtpPurpose.ResetPassword, code)),
            Task.Run(() => _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(code))),
            Task.Run(() => _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(code))));

        (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, code)).Should().NotBe(OtpVerifyResult.Valid);
    }

    [Fact]
    public async Task AWrongGuessDoesNotExtendTheCodesLife()
    {
        // G7: mỗi lượt sai từng ghi lại bản ghi với TTL đủ mười phút.
        var code = await IssueAsync(OtpPurpose.ResetPassword);
        _clock.Now = _clock.Now.AddMinutes(9);
        await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, WrongGuess(code));

        _clock.Now = _clock.Now.AddMinutes(1);

        (await _service.VerifyAsync(Email, OtpPurpose.ResetPassword, code)).Should().Be(OtpVerifyResult.Invalid);
    }

    [Fact]
    public async Task ACodeJustBeforeExpiryIsAccepted()
    {
        var code = await IssueAsync();
        _clock.Now = _clock.Now.AddMinutes(10).AddTicks(-1);

        (await _service.VerifyAsync(Email, OtpPurpose.VerifyEmail, code)).Should().Be(OtpVerifyResult.Valid);
    }

    private static string Sha256(string value)
        => Convert.ToHexStringLower(
            System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(value)));
}
