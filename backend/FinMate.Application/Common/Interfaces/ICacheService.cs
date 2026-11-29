namespace FinMate.Application.Common.Interfaces;

public interface ICacheService
{
    Task<T?> GetAsync<T>(string key, CancellationToken ct = default);
    Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default);
    Task RemoveAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Nguyên tử (Redis <c>SET NX EX</c>): chỉ ghi khi khoá chưa có. Trả true nếu chính lần gọi này ghi được, nên dùng làm khoá "chỉ một người thắng".
    /// Khoá ghi bằng hàm này là chuỗi thô: chỉ đọc lại bằng các hàm nguyên tử, không bằng <see cref="GetAsync{T}"/>; xoá bằng <see cref="RemoveAsync"/>.
    /// </summary>
    Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default);
}
