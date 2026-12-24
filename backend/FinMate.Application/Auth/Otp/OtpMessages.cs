namespace FinMate.Application.Auth.Otp;

/// <summary>Nội dung email. Text thuần: template HTML sai lại dễ rơi vào Spam hơn.</summary>
public static class OtpMessages
{
    public static (string Subject, string Body) VerifyEmail(string code) => (
        "FinMate — Mã xác minh email",
        $"""
        Chào bạn,

        Mã xác minh tài khoản FinMate của bạn là: {code}

        Mã có hiệu lực trong 10 phút và chỉ dùng được một lần.
        Nếu bạn không đăng ký FinMate, hãy bỏ qua email này.
        """);

    public static (string Subject, string Body) ResetPassword(string code) => (
        "FinMate — Mã đặt lại mật khẩu",
        $"""
        Chào bạn,

        Mã đặt lại mật khẩu FinMate của bạn là: {code}

        Mã có hiệu lực trong 10 phút và chỉ dùng được một lần.
        Nếu bạn không yêu cầu đặt lại mật khẩu, hãy bỏ qua email này — mật khẩu hiện tại
        của bạn vẫn còn nguyên.
        """);

    /// <summary>Mang mật khẩu tạm (quyết định 2026-12-24): hết hạn sau 72 giờ và phải đổi ở lần đăng nhập đầu.</summary>
    public static (string Subject, string Body) AccountCreatedByAdmin(string roleLabel, string password) => (
        "FinMate — Tài khoản của bạn đã được tạo",
        $"""
        Chào bạn,

        Quản trị viên đã tạo cho bạn một tài khoản FinMate với vai trò: {roleLabel}.

        Đăng nhập bằng đúng email này và mật khẩu tạm dưới đây, hệ thống sẽ yêu cầu bạn đổi mật khẩu ngay.

        Mật khẩu tạm: {password}

        Mật khẩu tạm hết hạn sau {(int)TemporaryPassword.Lifetime.TotalHours} giờ. Hết hạn thì chọn "Quên mật khẩu" ở trang đăng nhập.
        Không chuyển tiếp email này cho ai. Nếu bạn không mong đợi nó, hãy bỏ qua.
        """);

    public static (string Subject, string Body) OpsLogin(string code) => (
        "FinMate — Mã đăng nhập trang vận hành",
        $"""
        Chào bạn,

        Mã đăng nhập trang vận hành FinMate của bạn là: {code}

        Mã có hiệu lực trong 10 phút và chỉ dùng được một lần.
        Nếu không phải bạn đang đăng nhập, mật khẩu của bạn có thể đã bị lộ: hãy đổi mật khẩu và báo Admin ngay.
        """);

    public static (string Subject, string Body) DataExport(string code) => (
        "FinMate — Mã xác nhận tải dữ liệu",
        $"""
        Chào bạn,

        Mã xác nhận yêu cầu tải toàn bộ dữ liệu FinMate của bạn là: {code}

        Mã có hiệu lực trong 10 phút và chỉ dùng được một lần.

        Nếu không phải bạn đang yêu cầu, đừng đưa mã này cho ai: hãy đổi mật khẩu ngay.
        """);

    public static (string Subject, string Body) AccountDeletion(string code) => (
        "FinMate — Mã xác nhận xoá tài khoản",
        $"""
        Chào bạn,

        Mã xác nhận yêu cầu xoá tài khoản FinMate của bạn là: {code}

        Mã có hiệu lực trong 10 phút và chỉ dùng được một lần. Sau khi xác nhận, tài khoản bị khoá ngay và toàn bộ dữ liệu sẽ bị xoá.

        Nếu không phải bạn đang yêu cầu, đừng đưa mã này cho ai.
        """);

    /// <summary>Phase 98 (D17): báo đã nhận yêu cầu xoá. Người đã xin xoá không vào app được nữa nên chỉ còn email. Chỉ có ngày, không link.</summary>
    public static (string Subject, string Body) AccountDeletionReceived(DateTimeOffset scheduledHardDeleteAt, DateTimeOffset completeDueAt) => (
        "FinMate — Đã nhận yêu cầu xoá tài khoản",
        $"""
        Chào bạn,

        FinMate đã nhận yêu cầu xoá tài khoản của bạn. Tài khoản đã bị khoá.

        Dữ liệu sẽ được xoá vào khoảng ngày {Common.VietnamTime.DateOf(scheduledHardDeleteAt):dd/MM/yyyy}, chậm nhất ngày {Common.VietnamTime.DateOf(completeDueAt):dd/MM/yyyy}.

        Nếu bạn đổi ý trước thời điểm đó, hãy liên hệ bộ phận hỗ trợ của FinMate.
        """);

    /// <summary>Review PR #48 (G1): báo chủ email khi Google được liên kết vào tài khoản chưa xác minh và mật khẩu cũ bị xoá. Không mã, không link.</summary>
    public static (string Subject, string Body) GoogleLinked() => (
        "FinMate — Tài khoản của bạn vừa được liên kết với Google",
        """
        Chào bạn,

        Tài khoản FinMate dùng địa chỉ email này vừa được liên kết với tài khoản Google của bạn.

        Email này chưa từng được xác minh trước đó, nên mật khẩu cũ của tài khoản đã bị xoá và mọi phiên đăng nhập cũ đã bị đăng xuất.
        Từ nay bạn đăng nhập bằng Google. Muốn dùng thêm mật khẩu, hãy chọn "Quên mật khẩu" trong app.

        Nếu bạn không vừa đăng nhập FinMate bằng Google, hãy liên hệ bộ phận hỗ trợ của FinMate.
        """);

    /// <summary>Review PR #48 (TP3): quá nhiều lượt nhập sai mã; tạm dừng kiểm mã của email + mục đích này. Không mã, không link.</summary>
    public static (string Subject, string Body) OtpLocked() => (
        "FinMate — Tạm dừng nhập mã vì nhập sai nhiều lần",
        """
        Chào bạn,

        Có nhiều lần nhập sai mã xác nhận gửi tới địa chỉ email này. Để bảo vệ tài khoản, FinMate tạm dừng việc nhập mã
        (ví dụ mã đặt lại mật khẩu) trong một thời gian. Bạn vẫn đăng nhập được bằng mật khẩu hiện tại hoặc bằng Google.

        Nếu không phải bạn vừa nhập mã, có thể ai đó đang thử vào tài khoản của bạn. Mật khẩu hiện tại của bạn chưa bị đổi.
        """);
}
