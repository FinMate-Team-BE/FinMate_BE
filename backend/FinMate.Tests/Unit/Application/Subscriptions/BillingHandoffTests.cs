using FinMate.Application.Common.Interfaces;
using FinMate.Application.Subscriptions;
using FluentAssertions;
using Xunit;

namespace FinMate.Tests.Unit.Application.Subscriptions;

/// <summary>Review SePay G2: mã handoff trên URL chỉ đổi được MỘT phiên, kể cả khi hai request tới cùng lúc.</summary>
public class BillingHandoffTests
{
    /// <summary>
    /// Cache giữ mọi lần đọc thường (<see cref="GetAsync{T}"/>) cho tới khi đủ hai lần đọc, để hai request chắc chắn cùng thấy mã trước khi một bên xoá.
    /// Các hàm nguyên tử chạy dưới một khoá, như Redis.
    /// </summary>
    private sealed class RacingCache : ICacheService
    {
        private readonly object _gate = new();
        private readonly Dictionary<string, string> _items = [];
        private readonly TaskCompletionSource _bothRead = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;

        public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
        {
            string? raw;
            lock (_gate)
            {
                _items.TryGetValue(key, out raw);
            }

            if (Interlocked.Increment(ref _reads) >= 2)
            {
                _bothRead.TrySetResult();
            }

            await Task.WhenAny(_bothRead.Task, Task.Delay(TimeSpan.FromSeconds(2)));
            return raw is null ? default : System.Text.Json.JsonSerializer.Deserialize<T>(raw);
        }

        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
        {
            lock (_gate)
            {
                _items[key] = System.Text.Json.JsonSerializer.Serialize(value);
            }

            return Task.CompletedTask;
        }

        public Task RemoveAsync(string key, CancellationToken ct = default)
        {
            lock (_gate)
            {
                _items.Remove(key);
            }

            return Task.CompletedTask;
        }

        public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default)
        {
            lock (_gate)
            {
                return Task.FromResult(_items.TryAdd(key, value));
            }
        }

        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default)
        {
            lock (_gate)
            {
                return Task.FromResult(_items.Remove(key, out var value) ? value : null);
            }
        }
    }

    [Fact]
    public async Task TwoSimultaneousExchangesOfOneCode_OpenOnlyOneSession()
    {
        var cache = new RacingCache();
        var store = new BillingWebSessionStore(cache);
        var userId = Guid.NewGuid();
        var code = await store.IssueHandoffAsync(userId);

        var results = await Task.WhenAll(Task.Run(() => store.ConsumeHandoffAsync(code)), Task.Run(() => store.ConsumeHandoffAsync(code)));

        results.Count(r => r == userId).Should().Be(1);
        results.Count(r => r is null).Should().Be(1);
    }

    [Fact]
    public async Task AnExchangedCodeCannotBeUsedAgain()
    {
        var store = new BillingWebSessionStore(new RacingCache());
        var code = await store.IssueHandoffAsync(Guid.NewGuid());

        (await store.ConsumeHandoffAsync(code)).Should().NotBeNull();
        (await store.ConsumeHandoffAsync(code)).Should().BeNull();
    }
}
