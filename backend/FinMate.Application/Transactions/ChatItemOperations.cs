namespace FinMate.Application.Transactions;

/// <summary>
/// Các cặp <c>kind</c> / <c>operation</c> của lệnh chat (<c>ChatItemDraftDto</c>) mà backend chuyển xuống app. Lấy đúng theo những gì
/// <c>ai-service/app/services/item_parser.py</c> sinh ra. Lệnh ngoài danh sách không xuống app, vì app hiện coi mọi <c>operation</c> lạ là "đổi số tiền
/// mục vừa tạo": một lệnh mới hay một lỗi của ai-service sẽ thành sửa nhầm dữ liệu (review Phase 107). Thêm lệnh mới ở ai-service thì thêm ở đây,
/// sau khi app đã xử lý nó.
/// <c>repay</c> không nằm ở đây: <see cref="Commands.ChatCommandHandler"/> xử lý nó riêng, trước bước này.
/// </summary>
public static class ChatItemOperations
{
    private static readonly IReadOnlyDictionary<string, IReadOnlySet<string>> Allowed = new Dictionary<string, IReadOnlySet<string>>
    {
        // Tạo mới, và câu nối tiếp việc vừa tạo (update / add / delete).
        ["budget"] = new HashSet<string> { "create", "update", "add", "delete", "update_named", "delete_named" },
        ["budget_total"] = new HashSet<string> { "create", "update", "add", "delete" },
        ["recurring"] = new HashSet<string> { "create", "update", "add", "delete", "update_named", "delete_named", "pause_named", "resume_named" },
        ["loan"] = new HashSet<string> { "create", "update", "add", "delete", "update_named", "delete_named" },
        // Lệnh theo tên lên dữ liệu đã có.
        ["any"] = new HashSet<string> { "update_named", "delete_named" },
        ["goal"] = new HashSet<string> { "contribute_named", "update_named", "reschedule_named", "delete_named" },
        ["transaction"] = new HashSet<string> { "update_named", "recategorize_named", "delete_named" },
        ["transfer"] = new HashSet<string> { "transfer" },
    };

    /// <summary>Câu trả lời thay cho một lệnh không chuyển xuống app.</summary>
    public const string UnsupportedReply = "Mình chưa làm được việc này trong chat. Bạn nói lại cụ thể hơn, hoặc làm ở màn tương ứng trong app nhé.";

    public static bool IsAllowed(string? kind, string? operation)
        => kind is not null && operation is not null && Allowed.TryGetValue(kind, out var operations) && operations.Contains(operation);

    /// <summary>Chuỗi an toàn để ghi log: chỉ chữ thường, số và gạch dưới, tối đa 40 ký tự. Không bao giờ là nội dung tin nhắn.</summary>
    public static string ForLog(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return "(none)";
        }

        var kept = new string(value.Where(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_').Take(40).ToArray());
        return kept.Length == value.Length ? kept : $"{kept}~";
    }
}
