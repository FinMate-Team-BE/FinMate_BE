using System.Text.Json;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Caching.StackExchangeRedis;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StackExchange.Redis;

namespace FinMate.Infrastructure.Caching;

public class RedisCacheService : ICacheService
{
    private readonly IDistributedCache _cache;
    private readonly IConnectionMultiplexer _redis;
    private readonly ILogger<RedisCacheService> _logger;
    private readonly string _prefix;

    /// <param name="options">Chính cấu hình mà <c>AddStackExchangeRedisCache</c> đặt cho <see cref="IDistributedCache"/>: các khoá đi thẳng vào Redis mang cùng
    /// tiền tố <c>InstanceName</c>, để <see cref="RemoveAsync"/> (qua IDistributedCache) xoá đúng khoá đó.</param>
    public RedisCacheService(IDistributedCache cache, IConnectionMultiplexer redis, ILogger<RedisCacheService> logger, IOptions<RedisCacheOptions> options)
    {
        _cache = cache;
        _redis = redis;
        _logger = logger;
        _prefix = options.Value.InstanceName ?? string.Empty;
    }

    public async Task<T?> GetAsync<T>(string key, CancellationToken ct = default)
    {
        var json = await _cache.GetStringAsync(key, ct);
        return json is null ? default : JsonSerializer.Deserialize<T>(json);
    }

    public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(value);
        return _cache.SetStringAsync(key, json, new DistributedCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = ttl,
        }, ct);
    }

    public Task RemoveAsync(string key, CancellationToken ct = default) => _cache.RemoveAsync(key, ct);

    public const string UnavailableCode = "CACHE_UNAVAILABLE";

    // IDistributedCache không có lệnh nguyên tử nào (và lưu mỗi giá trị thành hash), nên các hàm dưới đi thẳng vào Redis với khoá chuỗi thô.
    // Redis sập thì chặn, không cho qua (review PR #47): khoá "chỉ một người thắng" trả 503 thay vì để mọi người cùng thắng; đổi mã một lần coi như mã sai.
    // Log không kèm khoá: khoá có thể chứa mã handoff hay id người dùng.

    public async Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default)
    {
        try
        {
            return await _redis.GetDatabase().StringSetAsync(_prefix + key, value, ttl, When.NotExists);
        }
        catch (Exception ex) when (IsRedisFailure(ex))
        {
            _logger.LogWarning("Redis không phản hồi khi đặt khoá nguyên tử ({ExceptionType}); từ chối yêu cầu", ex.GetType().Name);
            throw new ServiceUnavailableException(UnavailableCode, "Hệ thống đang bận. Vui lòng thử lại sau ít phút.");
        }
    }

    public async Task<string?> GetDeleteAsync(string key, CancellationToken ct = default)
    {
        try
        {
            return await _redis.GetDatabase().StringGetDeleteAsync(_prefix + key);
        }
        catch (Exception ex) when (IsRedisFailure(ex))
        {
            _logger.LogWarning("Redis không phản hồi khi đọc-xoá khoá nguyên tử ({ExceptionType}); coi như không có", ex.GetType().Name);
            return null;
        }
    }

    /// <summary>
    /// Bộ đếm cửa sổ cố định trong một script. Review PR #50: hạn đặt theo TTL thật (<c>PTTL</c> &lt; 0 nghĩa là khoá vừa sinh ra hoặc lỡ mất
    /// hạn), không suy từ giá trị: bộ đếm trả về 0 rồi tăng lại 1 không được làm mới hạn. Trả lượt (delta âm) trên khoá không còn thì trả 0
    /// và không tạo khoá âm.
    /// </summary>
    private const string IncrementScript = """
        if tonumber(ARGV[1]) < 0 and redis.call('EXISTS', KEYS[1]) == 0 then return 0 end
        local v = redis.call('INCRBY', KEYS[1], ARGV[1])
        if redis.call('PTTL', KEYS[1]) < 0 then redis.call('PEXPIRE', KEYS[1], ARGV[2]) end
        return v
        """;

    public async Task<long> IncrementAsync(string key, long delta, TimeSpan ttl, CancellationToken ct = default)
    {
        try
        {
            var result = await _redis.GetDatabase().ScriptEvaluateAsync(
                IncrementScript, [(RedisKey)(_prefix + key)], [delta, (long)ttl.TotalMilliseconds]);
            return (long)result;
        }
        catch (Exception ex) when (IsRedisFailure(ex))
        {
            // Chặn chứ không cho qua: bộ đếm lượt sai không đếm được thì không được để ai đoán tiếp.
            _logger.LogWarning("Redis không phản hồi khi tăng bộ đếm nguyên tử ({ExceptionType}); từ chối yêu cầu", ex.GetType().Name);
            throw new ServiceUnavailableException(UnavailableCode, "Hệ thống đang bận. Vui lòng thử lại sau ít phút.");
        }
    }

    /// <summary><c>RedisTimeoutException</c> kế thừa <c>TimeoutException</c>, không phải <c>RedisException</c>.</summary>
    private static bool IsRedisFailure(Exception ex) => ex is RedisException or RedisTimeoutException;
}
