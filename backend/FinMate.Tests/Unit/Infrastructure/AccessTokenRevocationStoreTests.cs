using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Caching;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FinMate.Tests.Unit.Infrastructure;

public class AccessTokenRevocationStoreTests
{
    private readonly FakeCache _cache = new();
    private readonly FixedClock _clock = new(DateTimeOffset.FromUnixTimeMilliseconds(100_500)); // 100,5 s
    private readonly Guid _user = Guid.NewGuid();

    private AccessTokenRevocationStore Store(ICacheService? cache = null) => new(
        cache ?? _cache,
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["JWT_ACCESS_TTL_MINUTES"] = "15" }).Build(),
        NullLogger<AccessTokenRevocationStore>.Instance,
        _clock);

    // Mốc thu hồi ở thời điểm 100 500 ms (giây 100).
    private static AccessTokenIssuedAt Ms(long unixMs) => new(unixMs, unixMs / 1000);
    private static AccessTokenIssuedAt SecondsOnly(long unixSeconds) => new(null, unixSeconds);

    [Fact]
    public async Task NothingIsRevokedUntilSomeoneRevokes()
    {
        (await Store().IsRevokedAsync(_user, Ms(100_000))).Should().BeFalse();
        (await Store().IsRevokedAsync(_user, AccessTokenIssuedAt.Unknown)).Should().BeFalse();
    }

    [Fact]
    public async Task ATokenIssuedLaterInTheSameSecondAsTheRevocationStaysValid()
    {
        // Thu hồi rồi cấp phiên mới trong cùng request (đổi mật khẩu, liên kết Google): token mới phải dùng được ngay,
        // dù cùng giây với mốc. Cách "+1 giây" cũ chặn luôn token này.
        await Store().RevokeAllAsync(_user);

        (await Store().IsRevokedAsync(_user, Ms(100_500))).Should().BeFalse("cấp đúng mili giây của mốc, tức là sau lệnh thu hồi");
        (await Store().IsRevokedAsync(_user, Ms(100_501))).Should().BeFalse();
        (await Store().IsRevokedAsync(_user, Ms(101_000))).Should().BeFalse();
    }

    [Fact]
    public async Task ATokenIssuedBeforeTheMarkIsRevoked_EvenInTheSameSecond()
    {
        await Store().RevokeAllAsync(_user);

        (await Store().IsRevokedAsync(_user, Ms(100_499))).Should().BeTrue();
        (await Store().IsRevokedAsync(_user, Ms(100_000))).Should().BeTrue();
        (await Store().IsRevokedAsync(_user, Ms(50_000))).Should().BeTrue();
    }

    [Fact]
    public async Task ATokenWithOnlyIatIsComparedBySecondsAsBefore()
    {
        // Token cấp trước khi có claim iat_ms: không biết mili giây nên thu hồi mọi token cấp tới hết giây của mốc (quy tắc cũ).
        await Store().RevokeAllAsync(_user);

        (await Store().IsRevokedAsync(_user, SecondsOnly(100))).Should().BeTrue();
        (await Store().IsRevokedAsync(_user, SecondsOnly(99))).Should().BeTrue();
        (await Store().IsRevokedAsync(_user, SecondsOnly(101))).Should().BeFalse();
    }

    [Fact]
    public async Task ATokenWithoutAnyIssuedAtIsRevokedOnceAMarkExists()
    {
        // Không so được với mốc; thà thu hồi (còn sống tối đa một TTL) hơn để lọt.
        await Store().RevokeAllAsync(_user);

        (await Store().IsRevokedAsync(_user, AccessTokenIssuedAt.Unknown)).Should().BeTrue();
    }

    [Fact]
    public async Task RevocationOfOneUserDoesNotAffectAnother()
    {
        await Store().RevokeAllAsync(_user);

        (await Store().IsRevokedAsync(Guid.NewGuid(), Ms(100_000))).Should().BeFalse();
    }

    [Fact]
    public async Task AMarkWrittenInSecondsByTheOldVersionIsNotReadAsMilliseconds()
    {
        // Bản cũ lưu mốc (giây) ở khoá khác; đọc nhầm sang mili giây thì mọi token đều "cấp sau mốc" và lọt.
        // Khoá mới tách hẳn nên mốc cũ bị bỏ qua (fail-open đúng một TTL quanh lần triển khai).
        await _cache.SetAsync($"auth:revoked-before:{_user}", 101L, TimeSpan.FromMinutes(16));

        (await Store().IsRevokedAsync(_user, Ms(100_000))).Should().BeFalse();
    }

    [Fact]
    public async Task WhenTheCacheIsDownCheckingFailsOpenAndRevokingDoesNotThrow()
    {
        // Redis sập không được khóa cả hệ thống; DB vẫn là nguồn sự thật (refresh token đã bị thu hồi, lần refresh sau bị chặn).
        var broken = new FakeCache { Throw = true };

        (await Store(broken).IsRevokedAsync(_user, Ms(100_000))).Should().BeFalse();
        var act = () => Store(broken).RevokeAllAsync(_user);
        await act.Should().NotThrowAsync();
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class FakeCache : ICacheService
    {
        public bool Throw { get; init; }
        private readonly Dictionary<string, string> _items = new();

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
        {
            if (Throw) throw new InvalidOperationException("redis down");
            return Task.FromResult(_items.TryGetValue(key, out var json)
                ? System.Text.Json.JsonSerializer.Deserialize<T>(json)
                : default);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
        {
            if (Throw) throw new InvalidOperationException("redis down");
            _items[key] = System.Text.Json.JsonSerializer.Serialize(value);
            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key, CancellationToken ct = default)
        {
            _items.Remove(key);
            return Task.CompletedTask;
        }

        // Kho thu hồi token không dùng hai hàm nguyên tử; gọi tới là sai ý test.
        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
