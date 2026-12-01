using FinMate.Application.Auth.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.Caching;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Auth;

/// <summary>
/// Ultrareview PR #51: thu hồi chạy SAU khi đã commit, nên không được bỏ dở khi request bị huỷ đúng lúc đó (đóng tab, hết thời gian). Kho thu hồi nuốt lỗi
/// huỷ, nên dùng token của request thì mốc không được ghi mà không ai biết; với liên kết Google, google_id đã lưu nên lần sau không thu hồi lại nữa.
/// Bộ nhớ đệm giả ở đây tôn trọng token huỷ như Redis thật.
/// </summary>
public class PostCommitRevocationTests
{
    private readonly CancellationHonoringCache _cache = new();
    private readonly AccessTokenRevocationStore _store;

    public PostCommitRevocationTests()
    {
        _store = new AccessTokenRevocationStore(
            _cache,
            new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["JWT_ACCESS_TTL_MINUTES"] = "15" }).Build(),
            NullLogger<AccessTokenRevocationStore>.Instance);
    }

    private static AccessTokenIssuedAt IssuedSecondsAgo(int seconds)
    {
        var at = DateTimeOffset.UtcNow.AddSeconds(-seconds);
        return new AccessTokenIssuedAt(at.ToUnixTimeMilliseconds(), at.ToUnixTimeSeconds());
    }

    [Fact]
    public async Task GoogleLink_CancelledRightAfterCommit_StillRevokesTheOldAccessTokenAndTellsTheOwner()
    {
        using var cts = new CancellationTokenSource();
        var users = new Mock<IUserRepository>();
        var refresh = new Mock<IRefreshTokenRepository>();
        var verifier = new Mock<IGoogleTokenVerifier>();
        var tokens = new Mock<ITokenService>();
        var audit = new Mock<IAuditLogService>();
        var email = new Mock<IEmailSender>();
        var info = new GoogleUserInfo("sub-1", "owner@gmail.com", true, "Owner");
        var squatter = new User { Id = Guid.NewGuid(), Email = info.Email, PasswordHash = "set-by-someone-else", DisplayName = "Squatter" };
        verifier.Setup(v => v.VerifyAsync("token", It.IsAny<CancellationToken>())).ReturnsAsync(info);
        users.Setup(r => r.GetByGoogleIdAsync(info.Sub, It.IsAny<CancellationToken>())).ReturnsAsync((User?)null);
        users.Setup(r => r.GetByEmailAsync(info.Email, It.IsAny<CancellationToken>())).ReturnsAsync(squatter);
        // Commit xong thì request bị huỷ.
        users.Setup(r => r.RunInTransactionAsync(It.IsAny<Func<Task>>(), It.IsAny<CancellationToken>()))
            .Returns(async (Func<Task> work, CancellationToken _) => { await work(); cts.Cancel(); });
        tokens.Setup(t => t.GenerateAccessToken(It.IsAny<User>())).Returns("access");
        tokens.Setup(t => t.GenerateRefreshToken()).Returns(new GeneratedRefreshToken("raw", "hash", DateTimeOffset.UtcNow.AddDays(30)));
        var handler = new GoogleLoginCommandHandler(
            users.Object, refresh.Object, verifier.Object, tokens.Object, audit.Object, new GoogleLoginCommandValidator(), email.Object, _store);

        try
        {
            await handler.HandleAsync(new GoogleLoginCommand("token", null), cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Phần cấp phiên mới cho chính request đó được phép dừng; chủ email đăng nhập lại là xong.
        }

        (await _store.IsRevokedAsync(squatter.Id, IssuedSecondsAgo(5))).Should().BeTrue("access token của kẻ đăng ký trước phải bị 401");
        email.Verify(e => e.SendAsync(info.Email, It.IsAny<string>(), It.IsAny<string>(), It.Is<CancellationToken>(t => !t.IsCancellationRequested)), Times.Once);
    }

    [Fact]
    public async Task RefreshReuse_CancelledRightAfterTheDatabaseRevocation_StillWritesTheMarkAndTheAudit()
    {
        using var cts = new CancellationTokenSource();
        var refresh = new Mock<IRefreshTokenRepository>();
        var tokens = new Mock<ITokenService>();
        var audit = new Mock<IAuditLogService>();
        var userId = Guid.NewGuid();
        tokens.Setup(t => t.HashToken("reused")).Returns("hash-of-reused");
        refresh.Setup(r => r.GetByTokenHashAsync("hash-of-reused", It.IsAny<CancellationToken>())).ReturnsAsync(new RefreshToken
        {
            Id = Guid.NewGuid(), UserId = userId, TokenHash = "hash-of-reused", ExpiresAt = DateTimeOffset.UtcNow.AddDays(10),
            RevokedAt = DateTimeOffset.UtcNow.AddMinutes(-5), ReplacedByTokenHash = "hash-of-next",
        });
        // Thu hồi refresh token trong DB xong thì request bị huỷ.
        refresh.Setup(r => r.RevokeAllForUserAsync(userId, It.IsAny<CancellationToken>())).Callback(() => cts.Cancel()).Returns(Task.CompletedTask);
        var handler = new RefreshTokenCommandHandler(refresh.Object, Mock.Of<IUserRepository>(), tokens.Object, audit.Object, _store);

        var act = () => handler.HandleAsync(new RefreshTokenCommand("reused"), cts.Token);

        await act.Should().ThrowAsync<AuthenticationException>().Where(e => e.ErrorCode == AuthErrorCodes.TokenReuseDetected);
        (await _store.IsRevokedAsync(userId, IssuedSecondsAgo(5))).Should().BeTrue("mọi access token đang sống phải bị 401");
        audit.Verify(a => a.LogAsync(AuditEvents.TokenReuseDetected, userId, It.IsAny<string?>(), It.IsAny<object?>(),
            It.Is<CancellationToken>(t => !t.IsCancellationRequested)), Times.Once);
    }

    private sealed class CancellationHonoringCache : ICacheService
    {
        private readonly Dictionary<string, string> _items = new();

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            return Task.FromResult(_items.TryGetValue(key, out var json) ? System.Text.Json.JsonSerializer.Deserialize<T>(json) : default);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
        {
            ct.ThrowIfCancellationRequested();
            _items[key] = System.Text.Json.JsonSerializer.Serialize(value);
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key, CancellationToken ct = default) => Task.CompletedTask;
        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => throw new NotSupportedException();
    }
}
