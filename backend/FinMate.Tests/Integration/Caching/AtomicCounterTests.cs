using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Caching;
using FluentAssertions;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using StackExchange.Redis;
using Testcontainers.Redis;
using Xunit;

namespace FinMate.Tests.Integration.Caching;

/// <summary>
/// Review PR #50: <see cref="ICacheService.IncrementAsync"/> là bộ đếm cửa sổ cố định. Hạn chỉ đặt khi khoá chưa có hạn, không bao giờ làm mới
/// hạn của khoá đang có; trả lượt (delta âm) trên khoá không còn thì không tạo khoá âm. Bản Redis từng coi "giá trị mới bằng delta" là khoá
/// mới, nên bộ đếm bị trả về 0 rồi tăng lại 1 được làm mới hạn. Cùng bộ test chạy trên Redis thật và trên bản trong bộ nhớ.
/// </summary>
public abstract class AtomicCounterContract
{
    protected abstract ICacheService Cache { get; }

    /// <summary>Hạn còn lại của khoá, null nếu khoá không tồn tại hoặc không có hạn.</summary>
    protected abstract Task<TimeSpan?> TimeToLiveAsync(string key);

    protected abstract Task<bool> ExistsAsync(string key);

    private static string NewKey() => $"counter-test:{Guid.NewGuid():N}";

    [Fact]
    public async Task ANewKeyGetsTheWindow()
    {
        var key = NewKey();

        (await Cache.IncrementAsync(key, 1, TimeSpan.FromSeconds(30))).Should().Be(1);

        (await TimeToLiveAsync(key)).Should().NotBeNull().And.Subject!.Value.Should().BeLessOrEqualTo(TimeSpan.FromSeconds(30)).And.BeGreaterThan(TimeSpan.Zero);
    }

    [Fact]
    public async Task ACounterRefundedToZeroKeepsItsOriginalWindowWhenItRisesAgain()
    {
        var key = NewKey();
        await Cache.IncrementAsync(key, 1, TimeSpan.FromSeconds(10));
        (await Cache.IncrementAsync(key, -1, TimeSpan.FromSeconds(10))).Should().Be(0);

        (await Cache.IncrementAsync(key, 1, TimeSpan.FromMinutes(5))).Should().Be(1);

        (await TimeToLiveAsync(key)).Should().NotBeNull().And.Subject!.Value.Should().BeLessOrEqualTo(TimeSpan.FromSeconds(10),
            "khoá đã có hạn thì không được làm mới hạn, kể cả khi giá trị vừa từ 0 lên 1");
    }

    [Fact]
    public async Task AnIncrementOnALiveKeyNeverExtendsIt()
    {
        var key = NewKey();
        await Cache.IncrementAsync(key, 1, TimeSpan.FromSeconds(10));

        await Cache.IncrementAsync(key, 1, TimeSpan.FromMinutes(5));

        (await TimeToLiveAsync(key))!.Value.Should().BeLessOrEqualTo(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ARefundOnAMissingKeyCreatesNothing()
    {
        var key = NewKey();

        (await Cache.IncrementAsync(key, -1, TimeSpan.FromMinutes(1))).Should().Be(0);

        (await ExistsAsync(key)).Should().BeFalse("trả lượt trên bộ đếm đã hết hạn không được để lại khoá âm");
    }

    [Fact]
    public async Task ARefundOnAnExpiredKeyCreatesNothing()
    {
        var key = NewKey();
        await Cache.IncrementAsync(key, 1, TimeSpan.FromMilliseconds(200));
        await Task.Delay(600);

        (await Cache.IncrementAsync(key, -1, TimeSpan.FromMinutes(1))).Should().Be(0);

        (await ExistsAsync(key)).Should().BeFalse();
    }
}

public sealed class InMemoryAtomicCounterTests : AtomicCounterContract
{
    private readonly InMemoryCacheService _cache = new();

    protected override ICacheService Cache => _cache;

    protected override Task<TimeSpan?> TimeToLiveAsync(string key) => Task.FromResult(_cache.TimeToLive(key));

    protected override Task<bool> ExistsAsync(string key) => Task.FromResult(_cache.TimeToLive(key) is not null);
}

[Collection("Integration")]
public sealed class RedisAtomicCounterTests : AtomicCounterContract, IAsyncLifetime
{
    private const string Prefix = "finmate-test:";

    private readonly RedisContainer _redis = new RedisBuilder().WithImage("redis:7-alpine").Build();
    private ConnectionMultiplexer? _connection;
    private RedisCacheService? _cache;

    public async Task InitializeAsync()
    {
        await _redis.StartAsync();
        _connection = await ConnectionMultiplexer.ConnectAsync(_redis.GetConnectionString());
        var options = Options.Create(new RedisCacheOptions { Configuration = _redis.GetConnectionString(), InstanceName = Prefix });
        _cache = new RedisCacheService(new RedisCache(options), _connection, NullLogger<RedisCacheService>.Instance, options);
    }

    public async Task DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }

        await _redis.DisposeAsync();
    }

    protected override ICacheService Cache => _cache!;

    protected override async Task<TimeSpan?> TimeToLiveAsync(string key) => await _connection!.GetDatabase().KeyTimeToLiveAsync(Prefix + key);

    protected override Task<bool> ExistsAsync(string key) => _connection!.GetDatabase().KeyExistsAsync(Prefix + key);

    [Fact]
    public async Task AKeyThatLostItsExpiryGetsOneOnTheNextIncrement()
    {
        const string key = "counter-test:persisted";
        await Cache.IncrementAsync(key, 1, TimeSpan.FromSeconds(30));
        await _connection!.GetDatabase().KeyPersistAsync(Prefix + key);

        await Cache.IncrementAsync(key, 1, TimeSpan.FromSeconds(30));

        (await TimeToLiveAsync(key)).Should().NotBeNull("một bộ đếm không có hạn sẽ sống mãi và khoá người dùng vĩnh viễn");
    }
}
