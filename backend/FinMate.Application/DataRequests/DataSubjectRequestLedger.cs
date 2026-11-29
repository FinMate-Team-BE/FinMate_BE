using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.DataRequests;

/// <summary>Nơi duy nhất tạo và đóng dòng sổ từ các đường của khách (xoá tài khoản, xuất gói). Không tự lưu: người gọi lưu một lần (S3, D7).</summary>
public interface IDataSubjectRequestLedger
{
    /// <summary>
    /// Vào sổ một yêu cầu xoá vừa tạo và đặt <see cref="DataDeletionRequest.ScheduledHardDeleteAt"/> theo cấu hình (S1).
    /// <paramref name="deletion"/> phải đã có <c>Id</c>. Có dòng <c>erasure</c> đang mở do nhân viên tạo thì gắn vào đó.
    /// </summary>
    /// <returns>Hạn hoàn thành của dòng sổ (S4: trả về cho app).</returns>
    Task<DateTimeOffset> RecordErasureAsync(DataDeletionRequest deletion, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>Yêu cầu xoá bị huỷ → dòng <c>withdrawn</c>. Không có dòng (yêu cầu trước Phase 98 chưa qua backfill) thì bỏ qua.</summary>
    Task WithdrawErasureAsync(Guid deletionRequestId, Guid? actorId, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>S5, D9: yêu cầu gói đầy đủ. Có dòng <c>access</c> đang mở thì gắn gói mới vào; chưa có thì tạo. <paramref name="export"/> phải đã có <c>Id</c>.</summary>
    Task RecordExportAsync(PersonalDataExport export, CancellationToken ct = default);

    /// <summary>
    /// D10 (a): ticket loại <c>PersonalDataRequest</c> vào sổ là dòng <c>other</c>, nguồn <c>ticket</c>, nhận lúc tạo ticket. Ngoại lệ có chủ ý:
    /// mốc tiếp nhận <b>được theo dõi</b> vì ticket cần người trả lời. Loại khác thì không làm gì.
    /// </summary>
    /// <returns>Dòng mới đang chờ lưu (để người gọi xử lý trùng khi hai ticket tạo cùng lúc), hoặc null nếu chỉ gom / không liên quan.</returns>
    Task<DataSubjectRequest?> RecordTicketAsync(SupportTicket ticket, CancellationToken ct = default);

    /// <summary>Lần lưu vừa lỗi vì khách đã có dòng mở từ ticket (chỉ mục duy nhất, Issue 8): hai ticket tạo cùng lúc.</summary>
    bool IsDuplicateOpenTicketRow(Exception exception);

    /// <summary>
    /// Sau lỗi trùng chỉ mục: đọc lại dòng mở nguồn ticket của khách. Còn dòng mở thì bỏ dòng mới đang chờ lưu và gom ticket vào đó (<c>linked</c>), trả true.
    /// Không còn (dòng kia vừa đóng giữa hai bước) thì GIỮ dòng mới đang chờ để lần lưu lại ghi nó, trả false — ticket không bao giờ mất theo dõi hạn. Không tự lưu.
    /// </summary>
    Task<bool> LinkToOpenTicketRowAsync(SupportTicket ticket, DataSubjectRequest pending, CancellationToken ct = default);

    /// <summary>
    /// Ticket vừa đóng (khách, nhân viên hay hệ thống tự đóng): ghi event <c>ticket_closed</c> (chỉ <c>ticketId</c>) lên các dòng đang mở gắn với nó —
    /// dòng có <c>TicketId</c> này, và với ticket <c>PersonalDataRequest</c> thì dòng mở từ ticket của khách (nơi các ticket sau được ghi <c>linked</c>).
    /// Không đổi trạng thái, hạn hay nhắc hạn: trạng thái ticket không phải trạng thái pháp lý của yêu cầu (kế hoạch mục 3, D10). Không tự lưu.
    /// </summary>
    Task RecordTicketClosedAsync(SupportTicket ticket, DateTimeOffset now, CancellationToken ct = default);

    /// <summary>S10: một tin nhân viên gửi khách (không phải ghi chú nội bộ) trên ticket làm đạt mốc tiếp nhận của dòng sổ gắn với ticket đó.</summary>
    Task AcknowledgeByTicketReplyAsync(Guid ticketId, Guid actorId, DateTimeOffset at, CancellationToken ct = default);
}

public sealed class DataSubjectRequestLedger(IDataSubjectRequestRepository requests, ISystemConfigProvider config) : IDataSubjectRequestLedger
{
    /// <summary>Gắn yêu cầu xoá vào dòng nhân viên tạo từ trước: không xoá cứng sớm hơn chừng này sau lúc khách bấm xoá.</summary>
    private static readonly TimeSpan MinimumNoticeWhenLinking = TimeSpan.FromDays(1);

    public async Task<DateTimeOffset> RecordErasureAsync(DataDeletionRequest deletion, DateTimeOffset now, CancellationToken ct = default)
    {
        var snapshot = await config.GetAsync(ct);
        var settings = snapshot.Document.DataRequests;
        var existing = await requests.FindOpenAsync(deletion.UserId, DataSubjectRequestType.Erasure, ct);

        if (existing is not null && existing.DeletionRequestId is null)
        {
            existing.DeletionRequestId = deletion.Id;
            existing.UpdatedAt = now;
            deletion.ScheduledHardDeleteAt = Max(DataRequestSchedule.HardDeleteAt(existing.CompleteDueAt, settings), now + MinimumNoticeWhenLinking);
            requests.AddEvent(Event(existing.Id, DataSubjectRequestEventKind.Linked, null, now, new { deletionRequestId = deletion.Id }));
            return existing.CompleteDueAt;
        }

        var request = NewRequest(deletion.UserId, DataSubjectRequestType.Erasure, DataSubjectRequestSource.AppDeletion, now, settings.Deadlines.Erasure, snapshot);
        request.DeletionRequestId = deletion.Id;
        deletion.ScheduledHardDeleteAt = DataRequestSchedule.HardDeleteAt(request.CompleteDueAt, settings);
        requests.Add(request);
        requests.AddEvent(Event(request.Id, DataSubjectRequestEventKind.Received, null, now, new { deletionRequestId = deletion.Id }));
        return request.CompleteDueAt;
    }

    public async Task WithdrawErasureAsync(Guid deletionRequestId, Guid? actorId, DateTimeOffset now, CancellationToken ct = default)
    {
        var request = await requests.GetByDeletionRequestAsync(deletionRequestId, ct);
        if (request is null || request.Status != DataSubjectRequestStatus.Open)
        {
            return;
        }

        request.Status = DataSubjectRequestStatus.Withdrawn;
        request.Outcome = DataSubjectRequestOutcome.DeletionCancelled;
        request.CompletedAt = now;
        request.UpdatedAt = now;
        requests.AddEvent(Event(request.Id, DataSubjectRequestEventKind.Withdrawn, actorId, now, new { outcome = DataRequestNames.Of(DataSubjectRequestOutcome.DeletionCancelled) }));
    }

    public async Task RecordExportAsync(PersonalDataExport export, CancellationToken ct = default)
    {
        var existing = await requests.FindOpenAsync(export.UserId, DataSubjectRequestType.Access, ct);
        if (existing is not null)
        {
            existing.ExportId = export.Id;
            existing.UpdatedAt = export.RequestedAt;
            requests.AddEvent(Event(existing.Id, DataSubjectRequestEventKind.Linked, null, export.RequestedAt, new { exportId = export.Id }));
            return;
        }

        var snapshot = await config.GetAsync(ct);
        var request = NewRequest(export.UserId, DataSubjectRequestType.Access, DataSubjectRequestSource.AppExport, export.RequestedAt,
            snapshot.Document.DataRequests.Deadlines.Access, snapshot);
        request.ExportId = export.Id;
        requests.Add(request);
        requests.AddEvent(Event(request.Id, DataSubjectRequestEventKind.Received, null, export.RequestedAt, new { exportId = export.Id }));
    }

    public async Task<DataSubjectRequest?> RecordTicketAsync(SupportTicket ticket, CancellationToken ct = default)
    {
        if (ticket.Category != SupportTicketCategory.PersonalDataRequest)
        {
            return null;
        }

        // Issue 8 (security review PR #43): tối đa một dòng mở từ ticket mỗi khách (DB giữ bằng chỉ mục duy nhất một phần); ticket thêm chỉ được ghi
        // `linked` vào dòng đó, nên tạo-đóng ticket liên tục không đẻ ra hàng loạt dòng mở. Đóng ticket không đóng dòng (mục 3, D10).
        if (await requests.FindOpenFromTicketAsync(ticket.RequesterUserId, ct) is { } open)
        {
            requests.AddEvent(Event(open.Id, DataSubjectRequestEventKind.Linked, null, ticket.CreatedAt, new { ticketId = ticket.Id }));
            return null;
        }

        var snapshot = await config.GetAsync(ct);
        var settings = snapshot.Document.DataRequests;
        var request = NewRequest(ticket.RequesterUserId, DataSubjectRequestType.Other, DataSubjectRequestSource.Ticket, ticket.CreatedAt, settings.Deadlines.Other, snapshot);
        request.AcknowledgedAt = null;
        request.AckDueAt = LegalDeadlineCalculator.Due(ticket.CreatedAt, settings.Deadlines.Acknowledge, settings);
        request.RuleSnapshot = DataRequestSchedule.Snapshot(DataSubjectRequestType.Other, settings.Deadlines.Other, settings.Deadlines.Acknowledge, snapshot.Version);
        request.TicketId = ticket.Id;
        requests.Add(request);
        requests.AddEvent(Event(request.Id, DataSubjectRequestEventKind.Received, null, ticket.CreatedAt, new { ticketId = ticket.Id }));
        return request;
    }

    public bool IsDuplicateOpenTicketRow(Exception exception) => requests.IsDuplicateOpenTicketRow(exception);

    public async Task<bool> LinkToOpenTicketRowAsync(SupportTicket ticket, DataSubjectRequest pending, CancellationToken ct = default)
    {
        // Đọc dòng mở TRƯỚC khi bỏ dòng mới (PR #43 [P1]): bỏ trước rồi mới thấy dòng kia đã đóng thì ticket được lưu mà không có dòng nào theo dõi hạn.
        if (await requests.FindOpenFromTicketAsync(ticket.RequesterUserId, ct) is not { } open)
        {
            return false;
        }

        requests.DiscardPending(pending.Id);
        requests.AddEvent(Event(open.Id, DataSubjectRequestEventKind.Linked, null, ticket.CreatedAt, new { ticketId = ticket.Id }));
        return true;
    }

    public async Task RecordTicketClosedAsync(SupportTicket ticket, DateTimeOffset now, CancellationToken ct = default)
    {
        var rows = (await requests.ListOpenForTicketAsync(ticket.Id, ct)).ToList();

        // Dòng mở từ ticket của khách chỉ nhận event khi ticket này thật sự thuộc về nó (đã được ghi linked); không thì một ticket cũ của yêu cầu
        // đã xong sẽ ghi "ticket_closed" vào lịch sử một yêu cầu khác (PR #43 [P2] (3)).
        if (ticket.Category == SupportTicketCategory.PersonalDataRequest
            && await requests.FindOpenFromTicketAsync(ticket.RequesterUserId, ct) is { } fromTickets && rows.All(r => r.Id != fromTickets.Id)
            && await requests.HasLinkedTicketAsync(fromTickets.Id, ticket.Id, ct))
        {
            rows.Add(fromTickets);
        }

        foreach (var row in rows)
        {
            requests.AddEvent(Event(row.Id, DataSubjectRequestEventKind.TicketClosed, null, now, new { ticketId = ticket.Id }));
        }
    }

    public async Task AcknowledgeByTicketReplyAsync(Guid ticketId, Guid actorId, DateTimeOffset at, CancellationToken ct = default)
    {
        foreach (var request in await requests.ListAwaitingAcknowledgementForTicketAsync(ticketId, ct))
        {
            request.AcknowledgedAt = at;
            request.UpdatedAt = at;
            requests.AddEvent(Event(request.Id, DataSubjectRequestEventKind.Acknowledged, actorId, at, new { ticketId }));
        }
    }

    /// <summary>Yêu cầu do hệ thống tạo: mốc tiếp nhận đạt ngay lúc nhận và không theo dõi (mục 7).</summary>
    private static DataSubjectRequest NewRequest(Guid userId, DataSubjectRequestType type, DataSubjectRequestSource source, DateTimeOffset receivedAt,
        DeadlineRule rule, SystemConfigSnapshot snapshot)
        => new()
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            Type = type,
            Source = source,
            Status = DataSubjectRequestStatus.Open,
            ReceivedAt = receivedAt,
            AcknowledgedAt = receivedAt,
            CompleteDueAt = LegalDeadlineCalculator.Due(receivedAt, rule, snapshot.Document.DataRequests),
            RuleSnapshot = DataRequestSchedule.Snapshot(type, rule, null, snapshot.Version),
            CreatedAt = receivedAt,
            UpdatedAt = receivedAt,
        };

    internal static DataSubjectRequestEvent Event(Guid requestId, DataSubjectRequestEventKind kind, Guid? actorId, DateTimeOffset at, object? detail)
        => new()
        {
            Id = Guid.NewGuid(),
            RequestId = requestId,
            Kind = kind,
            ActorUserId = actorId,
            At = at,
            Detail = detail is null ? null : JsonSerializer.Serialize(detail),
        };

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;
}

/// <summary>Các phép tính lịch dùng chung giữa sổ, backfill và test (hàm thuần).</summary>
public static class DataRequestSchedule
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>S1: lịch xoá cứng = hạn hoàn thành − số ngày dự phòng.</summary>
    public static DateTimeOffset HardDeleteAt(DateTimeOffset completeDueAt, DataRequestSettings settings)
        => completeDueAt - TimeSpan.FromDays(settings.ErasureSafetyDays);

    /// <summary>D3: quy tắc đã dùng lúc nhận.</summary>
    public static string Snapshot(DataSubjectRequestType type, DeadlineRule rule, DeadlineRule? acknowledge, int configVersion)
        => JsonSerializer.Serialize(new
        {
            type = type.ToString().ToLowerInvariant(),
            days = rule.Days,
            unit = rule.Unit,
            ackDays = acknowledge?.Days,
            ackUnit = acknowledge?.Unit,
            configVersion,
        }, Json);

    public static DeadlineRule RuleFor(DataSubjectRequestType type, DataRequestDeadlines deadlines) => type switch
    {
        DataSubjectRequestType.Access => deadlines.Access,
        DataSubjectRequestType.Erasure => deadlines.Erasure,
        _ => deadlines.Other,
    };
}
