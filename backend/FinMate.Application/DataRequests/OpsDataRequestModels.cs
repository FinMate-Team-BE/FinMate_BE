using System.Text;
using System.Text.Json;
using FinMate.Application.Common.Exceptions;
using FinMate.Domain.Enums;

namespace FinMate.Application.DataRequests;

public static class DataRequestErrorCodes
{
    public const string InvalidInput = "DATA_REQUEST_INVALID_INPUT";
    public const string AlreadyAssigned = "DATA_REQUEST_ALREADY_ASSIGNED";
    public const string AlreadyOpen = "DATA_REQUEST_ALREADY_OPEN";
    public const string NotOpen = "DATA_REQUEST_NOT_OPEN";
    public const string NotAssignee = "DATA_REQUEST_NOT_ASSIGNEE";
    public const string OwnRequest = "DATA_REQUEST_OWN";
    public const string InvalidAssignee = "DATA_REQUEST_INVALID_ASSIGNEE";
    public const string InvalidCustomer = "DATA_REQUEST_INVALID_CUSTOMER";
    public const string NotTracked = "DATA_REQUEST_ACK_NOT_TRACKED";
    public const string ClosedAutomatically = "DATA_REQUEST_CLOSED_AUTOMATICALLY";
    public const string TypeLocked = "DATA_REQUEST_TYPE_LOCKED";
    public const string LookupRateLimited = "DATA_REQUEST_LOOKUP_RATE_LIMITED";
}

/// <param name="Deleted">Khách đã bị xoá cứng: chỉ còn id.</param>
public sealed record OpsDataRequestCustomerDto(Guid? UserId, string? MaskedEmail, bool DeletionPending, bool Deleted);

public sealed record OpsDataRequestAssigneeDto(Guid UserId, string? DisplayName);

public sealed record OpsDataRequestDto(
    Guid Id,
    string Type,
    string Source,
    string Status,
    string? Outcome,
    DateTimeOffset ReceivedAt,
    DateTimeOffset? AckDueAt,
    DateTimeOffset? AcknowledgedAt,
    DateTimeOffset CompleteDueAt,
    DateTimeOffset? CompletedAt,
    OpsDataRequestAssigneeDto? Assignee,
    OpsDataRequestCustomerDto Customer,
    Guid? TicketId,
    bool Overdue,
    bool DueSoon);

public sealed record OpsDataRequestEventDto(string Kind, Guid? ActorUserId, DateTimeOffset At, JsonElement? Detail);

public sealed record OpsDataRequestDetailDto(OpsDataRequestDto Request, JsonElement RuleSnapshot, DateTimeOffset? ScheduledHardDeleteAt, IReadOnlyList<OpsDataRequestEventDto> Events);

public sealed record OpsDataRequestPageDto(IReadOnlyList<OpsDataRequestDto> Items, string? NextCursor);

public sealed record OpsDataRequestListQuery(string? Status, string? Type, string? Assignee, string? Due, string? Cursor, int? Limit);

/// <param name="Channel"><c>email</c>, <c>ticket</c> hoặc <c>other</c> — chỉ ghi vào lịch sử.</param>
/// <param name="ReceivedAt">Lúc khách gửi yêu cầu (không phải lúc nhập). Có <paramref name="TicketId"/> thì lấy lúc tạo ticket.</param>
public sealed record CreateOpsDataRequest(string? Type, string? Channel, DateTimeOffset? ReceivedAt, Guid? TicketId, Guid? CustomerUserId);

public sealed record DataRequestCustomerLookupDto(Guid UserId, string MaskedEmail, bool DeletionPending);

/// <summary>Đổi tên enum sang dạng chữ của API (snake_case như trong DB) và ngược lại.</summary>
public static class DataRequestNames
{
    public static string Of<T>(T value)
        where T : struct, Enum
        => System.Text.RegularExpressions.Regex.Replace(value.ToString(), "(?<!^)([A-Z])", "_$1").ToLowerInvariant();

    public static T Parse<T>(string? value, string field)
        where T : struct, Enum
    {
        if (!string.IsNullOrWhiteSpace(value) && Enum.TryParse<T>(value.Replace("_", string.Empty), true, out var parsed) && Enum.IsDefined(parsed)
            && !int.TryParse(value, out _))
        {
            return parsed;
        }

        throw new BusinessRuleException(DataRequestErrorCodes.InvalidInput, $"Giá trị {field} không hợp lệ.");
    }
}

/// <summary>Con trỏ phân trang (hạn hoàn thành, id) dạng base64url. Không chứa gì về khách.</summary>
public static class DataRequestCursor
{
    public static string Encode(DateTimeOffset due, Guid id)
        => Convert.ToBase64String(Encoding.UTF8.GetBytes($"{due.UtcTicks}|{id:N}")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static (DateTimeOffset Due, Guid Id)? Decode(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor))
        {
            return null;
        }

        try
        {
            var padded = cursor.Replace('-', '+').Replace('_', '/');
            padded = padded.PadRight(padded.Length + ((4 - (padded.Length % 4)) % 4), '=');
            var parts = Encoding.UTF8.GetString(Convert.FromBase64String(padded)).Split('|');
            return (new DateTimeOffset(long.Parse(parts[0], System.Globalization.CultureInfo.InvariantCulture), TimeSpan.Zero), Guid.ParseExact(parts[1], "N"));
        }
        catch (Exception ex) when (ex is FormatException or IndexOutOfRangeException or ArgumentException or OverflowException)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.InvalidInput, "Con trỏ phân trang không hợp lệ.");
        }
    }
}
