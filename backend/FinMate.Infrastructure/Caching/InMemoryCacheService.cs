using System.Text.Json;
using FinMate.Application.Common.Interfaces;

namespace FinMate.Infrastructure.Caching;

/// <summary>
/// <see cref="ICacheService"/> trong bộ nhớ một tiến trình, cùng ngữ nghĩa với bản Redis kể cả các hàm nguyên tử (một khoá lock cho mọi thao tác).
/// Dùng cho test tích hợp; không dùng khi chạy nhiều instance.
/// </summary>
public sealed class InMemoryCacheService : ICacheService
{
    private readonly object _gate = new();
    private readonly Dictionary<string, (string Value, DateTimeOffset ExpiresAt)> _entries = new();

    public Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var raw = Read(key);
        return Task.FromResult(raw is null ? default : JsonSerializer.Deserialize<T>(raw));
    }

    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _entries[key] = (JsonSerializer.Serialize(value), DateTimeOffset.UtcNow.Add(ttl));
        }

        return Task.CompletedTask;
    }

    public Task RemoveAsync(string key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _entries.Remove(key);
        }

        return Task.CompletedTask;
    }

    public Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (LiveValue(key) is not null)
            {
                return Task.FromResult(false);
            }

            _entries[key] = (value, DateTimeOffset.UtcNow.Add(ttl));
            return Task.FromResult(true);
        }
    }

    public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var value = LiveValue(key);
            _entries.Remove(key);
            return Task.FromResult(value);
        }
    }

    private string? Read(string key)
    {
        lock (_gate)
        {
            return LiveValue(key);
        }
    }

    /// <summary>Gọi khi đang giữ <see cref="_gate"/>. Khoá hết hạn bị xoá ngay khi gặp.</summary>
    private string? LiveValue(string key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return null;
        }

        if (entry.ExpiresAt > DateTimeOffset.UtcNow)
        {
            return entry.Value;
        }

        _entries.Remove(key);
        return null;
    }
}
