namespace FinMate.Application.Auth.Commands;

/// <param name="Password">Bắt buộc khi tài khoản có mật khẩu.</param>
/// <param name="Otp">Phase 98 (D17): bắt buộc khi tài khoản chỉ đăng nhập Google (không có mật khẩu); mã mục đích <c>AccountDeletion</c>.</param>
public record DeleteAccountCommand(Guid UserId, string? Password, string? Otp = null);

/// <summary>Phase 98 (S4): lịch xoá cứng và hạn hoàn thành theo cấu hình, để app hiện ngày cụ thể.</summary>
public record DeleteAccountResult(DateTimeOffset ScheduledHardDeleteAt, DateTimeOffset CompleteDueAt);
