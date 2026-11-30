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

    /// <summary>Nguyên tử (Redis <c>GETDEL</c>): đọc và xoá trong một lệnh; trong nhiều lời gọi cùng lúc chỉ một cái nhận được giá trị. Null nếu không có.</summary>
    Task<string?> GetDeleteAsync(string key, CancellationToken ct = default);

    /// <summary>
    /// Nguyên tử (Redis <c>INCRBY</c>): cộng <paramref name="delta"/> vào bộ đếm và trả giá trị mới. <paramref name="ttl"/> chỉ đặt khi khoá chưa có hạn
    /// (vừa được tạo), nên cửa sổ tính từ lần đếm đầu và không bị kéo dài, kể cả khi bộ đếm đã về 0 rồi tăng lại. Delta âm trên khoá không còn
    /// thì trả 0 và không tạo khoá. Khoá là chuỗi thô như <see cref="SetIfNotExistsAsync"/>. Thêm ở review PR #48 (bộ đếm OTP);
    /// bản mặc định ném lỗi để các cache giả trong test không phải viết lại hàm chúng không dùng.
    /// </summary>
    Task<long> IncrementAsync(string key, long delta, TimeSpan ttl, CancellationToken ct = default)
        => throw new NotSupportedException("Cache này không hỗ trợ bộ đếm nguyên tử.");
}
