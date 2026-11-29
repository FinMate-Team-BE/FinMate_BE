using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Transactions.Commands;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.Caching;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Transactions;

/// <summary>Greptile PR #47: lỗi hay huỷ ở bước tra lại sau khi lấy khoá không được để khoá treo, nếu không lần thử lại bị 409 tới hai phút.</summary>
public class ClientRequestReplayTests
{
    private const string Channel = "chat";

    private sealed class ListLogger : ILogger<ClientRequestReplay>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Entries.Add((logLevel, formatter(state, exception)));
    }

    /// <summary>Cache thật trong bộ nhớ, nhưng nhả khoá thì lỗi.</summary>
    private sealed class BrokenRemoveCache(ICacheService inner) : ICacheService
    {
        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => inner.GetAsync<T>(key, ct);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) => inner.SetAsync(key, value, ttl, ct);
        public Task RemoveAsync(string key, CancellationToken ct = default) => throw new InvalidOperationException("redis down while removing " + key);
        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default) => inner.SetIfNotExistsAsync(key, value, ttl, ct);
        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => inner.GetDeleteAsync(key, ct);
    }

    /// <summary>Lần tra thứ nhất (trước khoá) không thấy gì; lần thứ hai (sau khoá) ném <paramref name="failure"/>; từ lần ba trở đi không thấy gì.</summary>
    private static Mock<ITransactionRepository> FailingRecheck(Exception failure)
    {
        var transactions = new Mock<ITransactionRepository>();
        transactions.SetupSequence(t => t.GetByClientRequestIdAsync(It.IsAny<Guid>(), It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Transaction?)null)
            .ThrowsAsync(failure)
            .ReturnsAsync((Transaction?)null)
            .ReturnsAsync((Transaction?)null);
        return transactions;
    }

    public static TheoryData<Exception> RecheckFailures => new()
    {
        new InvalidOperationException("database unavailable"),
        new OperationCanceledException("request aborted"),
    };

    [Theory]
    [MemberData(nameof(RecheckFailures))]
    public async Task ARecheckThatFails_ReleasesTheLease_SoAnImmediateRetryRuns(Exception failure)
    {
        var cache = new InMemoryCacheService();
        var replay = new ClientRequestReplay(FailingRecheck(failure).Object, cache);
        var userId = Guid.NewGuid();
        var requestId = Guid.NewGuid();

        var first = () => replay.BeginAsync(Channel, userId, requestId);
        (await first.Should().ThrowAsync<Exception>()).Which.Should().BeSameAs(failure);

        var (saved, lease) = await replay.BeginAsync(Channel, userId, requestId);
        saved.Should().BeNull();
        lease.Should().NotBeNull("khoá của lần lỗi đã được nhả, nên lần thử lại không bị 409");
        await lease!.DisposeAsync();
    }

    [Fact]
    public async Task WhenReleasingAlsoFails_TheOriginalErrorIsThrown_AndTheWarningCarriesNoKey()
    {
        var failure = new InvalidOperationException("database unavailable");
        var logger = new ListLogger();
        var replay = new ClientRequestReplay(FailingRecheck(failure).Object, new BrokenRemoveCache(new InMemoryCacheService()), logger);
        var requestId = Guid.NewGuid();

        var act = () => replay.BeginAsync(Channel, Guid.NewGuid(), requestId);

        (await act.Should().ThrowAsync<InvalidOperationException>()).Which.Should().BeSameAs(failure);
        logger.Entries.Should().ContainSingle(e => e.Level == LogLevel.Warning);
        logger.Entries.Should().NotContain(e => e.Message.Contains(requestId.ToString()) || e.Message.Contains("client-request:"));
    }
}
