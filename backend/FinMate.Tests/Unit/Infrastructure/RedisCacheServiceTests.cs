using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Transactions.Commands;
using FinMate.Infrastructure.Caching;
using FluentAssertions;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;
using StackExchange.Redis;
using Xunit;

namespace FinMate.Tests.Unit.Infrastructure;

/// <summary>Review PR #47: khi Redis sập, các lệnh nguyên tử phải chặn (không cho qua) và không ghi khoá hay mã vào log.</summary>
public class RedisCacheServiceTests
{
    private const string SecretKey = "billing-handoff:abc123secret";

    private sealed class ListLogger : ILogger<RedisCacheService>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    public static TheoryData<Exception> RedisFailures => new()
    {
        new RedisConnectionException(ConnectionFailureType.UnableToConnect, "No connection is available"),
        new RedisTimeoutException("Timeout performing SET", CommandStatus.Sent),
    };

    private static (RedisCacheService Cache, ListLogger Logger) Down(Exception failure)
    {
        var database = new Mock<IDatabase>();
        database.Setup(d => d.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(), It.IsAny<When>())).ThrowsAsync(failure);
        database.Setup(d => d.StringGetDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>())).ThrowsAsync(failure);
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>())).Returns(database.Object);
        var logger = new ListLogger();
        return (new RedisCacheService(Mock.Of<IDistributedCache>(), redis.Object, logger, Options.Create(new RedisCacheOptions())), logger);
    }

    [Theory]
    [MemberData(nameof(RedisFailures))]
    public async Task SetIfNotExists_WhenRedisIsDown_Is503_AndLogsNoKey(Exception failure)
    {
        var (cache, logger) = Down(failure);

        var act = () => cache.SetIfNotExistsAsync(SecretKey, "1", TimeSpan.FromMinutes(1));

        (await act.Should().ThrowAsync<ServiceUnavailableException>()).Which.HttpStatusCode.Should().Be(503);
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
        logger.Entries.Should().NotContain(e => e.Message.Contains("abc123secret"));
    }

    [Theory]
    [MemberData(nameof(RedisFailures))]
    public async Task GetDelete_WhenRedisIsDown_FindsNothing_LikeAWrongCode_AndLogsNoKey(Exception failure)
    {
        var (cache, logger) = Down(failure);

        (await cache.GetDeleteAsync(SecretKey)).Should().BeNull();
        logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
        logger.Entries.Should().NotContain(e => e.Message.Contains("abc123secret"));
    }

    [Fact]
    public async Task Voice_WhenRedisIsDown_Is503_AndNeitherSttNorChatRuns()
    {
        var (cache, _) = Down(new RedisConnectionException(ConnectionFailureType.UnableToConnect, "No connection is available"));
        var transactions = new Mock<ITransactionRepository>();
        var stt = new Mock<ISttServiceClient>(MockBehavior.Strict);
        var chat = new Mock<IChatCommandHandler>(MockBehavior.Strict);
        var handler = new VoiceChatCommandHandler(stt.Object, chat.Object, new ClientRequestReplay(transactions.Object, cache));
        byte[] wav = [0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x41, 0x56, 0x45];

        var act = () => handler.HandleAsync(new VoiceChatCommand(Guid.NewGuid(), wav, "a.wav", "audio/wav", null, Guid.NewGuid()));

        await act.Should().ThrowAsync<ServiceUnavailableException>();
        stt.VerifyNoOtherCalls();
        chat.VerifyNoOtherCalls();
    }
    /// <summary>Review PR #47: khoá đi thẳng vào Redis mang đúng tiền tố InstanceName của IDistributedCache, nên RemoveAsync (qua IDistributedCache) xoá đúng nó.</summary>
    [Theory]
    [InlineData("finmate:", "finmate:billing-handoff:x")]
    [InlineData(null, "billing-handoff:x")]
    public async Task AtomicKeys_CarryTheDistributedCacheInstanceName(string? instanceName, string expectedKey)
    {
        var seen = new List<string>();
        var database = new Mock<IDatabase>();
        database.Setup(d => d.StringSetAsync(It.IsAny<RedisKey>(), It.IsAny<RedisValue>(), It.IsAny<TimeSpan?>(), It.IsAny<When>()))
            .Callback<RedisKey, RedisValue, TimeSpan?, When>((key, _, _, _) => seen.Add(key.ToString()))
            .ReturnsAsync(true);
        database.Setup(d => d.StringGetDeleteAsync(It.IsAny<RedisKey>(), It.IsAny<CommandFlags>()))
            .Callback<RedisKey, CommandFlags>((key, _) => seen.Add(key.ToString()))
            .ReturnsAsync(RedisValue.Null);
        var redis = new Mock<IConnectionMultiplexer>();
        redis.Setup(r => r.GetDatabase(It.IsAny<int>(), It.IsAny<object?>())).Returns(database.Object);
        var cache = new RedisCacheService(Mock.Of<IDistributedCache>(), redis.Object, new ListLogger(), Options.Create(new RedisCacheOptions { InstanceName = instanceName }));

        await cache.SetIfNotExistsAsync("billing-handoff:x", "1", TimeSpan.FromMinutes(1));
        await cache.GetDeleteAsync("billing-handoff:x");

        seen.Should().Equal(expectedKey, expectedKey);
    }
}
