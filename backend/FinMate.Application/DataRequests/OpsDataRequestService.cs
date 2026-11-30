using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;

namespace FinMate.Application.DataRequests;

public interface IOpsDataRequestService
{
    Task<OpsDataRequestPageDto> ListAsync(Guid actorId, OpsDataRequestListQuery query, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> GetAsync(Guid actorId, Guid id, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> CreateAsync(Guid actorId, CreateOpsDataRequest request, string? ip, CancellationToken ct = default);
    Task<DataRequestCustomerLookupDto> LookupCustomerAsync(Guid actorId, string? email, string? ip, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> ClaimAsync(Guid actorId, Guid id, string? ip, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> AssignAsync(Guid actorId, Guid id, Guid assigneeUserId, string? ip, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> AcknowledgeAsync(Guid actorId, Guid id, string? ip, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> ChangeTypeAsync(Guid actorId, Guid id, string? type, string? ip, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> CompleteAsync(Guid actorId, Guid id, string? ip, CancellationToken ct = default);
    Task<OpsDataRequestDetailDto> RejectAsync(Guid actorId, Guid id, string? outcome, string? ip, CancellationToken ct = default);
}

/// <summary>
/// Hàng chờ yêu cầu dữ liệu cá nhân của đội vận hành (Phase 98, D12, D13, S7). Quyền đọc từ DB mỗi lần qua <see cref="IOpsAccessService"/>.
/// Nhân viên không làm thay việc của khách: không tạo hay tải gói, không xoá sớm; <c>access</c> và <c>erasure</c> chỉ đóng tự động hoặc bị từ chối.
/// Audit và lịch sử chỉ có id, loại và mã: không email, tên hay nội dung của khách.
/// </summary>
public sealed class OpsDataRequestService(
    IDataSubjectRequestRepository requests,
    IOpsAccessService access,
    ISupportRepository support,
    IUserRepository users,
    ISystemConfigProvider config,
    IAuditLogService audit,
    TimeProvider clock) : IOpsDataRequestService
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 200;
    private const int MaxReceivedDaysAgo = 30;

    private static readonly DataSubjectRequestOutcome[] RejectOutcomes =
        [DataSubjectRequestOutcome.Unverifiable, DataSubjectRequestOutcome.NotARequest, DataSubjectRequestOutcome.Duplicate, DataSubjectRequestOutcome.CustomerWithdrew];

    public async Task<OpsDataRequestPageDto> ListAsync(Guid actorId, OpsDataRequestListQuery query, CancellationToken ct = default)
    {
        await access.RequireAsync(actorId, OpsCapability.HandleDataRequests, ct);
        var settings = (await config.GetAsync(ct)).Document.DataRequests;
        var now = clock.GetUtcNow();
        var limit = Math.Clamp(query.Limit ?? DefaultLimit, 1, MaxLimit);
        var cursor = DataRequestCursor.Decode(query.Cursor);
        var filter = new DataSubjectRequestListFilter(
            query.Status is DataRequestQueryValues.StatusClosed or DataRequestQueryValues.StatusAll ? query.Status : DataRequestQueryValues.StatusOpen,
            string.IsNullOrEmpty(query.Type) ? null : DataRequestNames.Parse<DataSubjectRequestType>(query.Type, "type"),
            query.Assignee,
            actorId,
            query.Due is DataRequestQueryValues.DueOverdue or DataRequestQueryValues.DueSoon ? query.Due : null,
            now,
            settings.DueSoonHours,
            cursor?.Due,
            cursor?.Id,
            limit + 1);
        var rows = await requests.ListAsync(filter, ct);
        var items = rows.Take(limit).Select(r => ToDto(r, now, settings.DueSoonHours)).ToList();
        var next = rows.Count > limit ? DataRequestCursor.Encode(items[^1].CompleteDueAt, items[^1].Id) : null;
        return new OpsDataRequestPageDto(items, next);
    }

    public async Task<OpsDataRequestDetailDto> GetAsync(Guid actorId, Guid id, CancellationToken ct = default)
    {
        await access.RequireAsync(actorId, OpsCapability.HandleDataRequests, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<OpsDataRequestDetailDto> CreateAsync(Guid actorId, CreateOpsDataRequest input, string? ip, CancellationToken ct = default)
    {
        var actor = await access.RequireAsync(actorId, OpsCapability.HandleDataRequests, ct);
        var type = DataRequestNames.Parse<DataSubjectRequestType>(input.Type, "type");
        var channel = input.Channel is { } c && DataRequestChannels.All.Contains(c)
            ? c
            : throw new BusinessRuleException(DataRequestErrorCodes.InvalidInput, "Kênh nhận phải là email, ticket hoặc other.");
        var now = clock.GetUtcNow();
        var (receivedAt, customerId, ticketId) = await ResolveOriginAsync(input, now, ct);
        if (customerId == actor.Id)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.OwnRequest, "Không xử lý yêu cầu của chính mình.");
        }

        await EnsureNoOpenDuplicateAsync(customerId, type, ct);
        await EnsureNoOpenTicketRowAsync(customerId, ticketId, ct);
        var request = await NewStaffRequestAsync(type, receivedAt, customerId, ticketId, actor.Id, now, ct);
        requests.Add(request);
        requests.AddEvent(DataSubjectRequestLedger.Event(request.Id, DataSubjectRequestEventKind.Received, actor.Id, now, new { channel, ticketId }));
        await SaveNewStaffRequestAsync(request.Id, customerId, actor.Id, now, ct);
        await audit.LogAsync(AuditEvents.OpsDataRequestCreated, actor.Id, ip, new { requestId = request.Id, type = DataRequestNames.Of(type), channel }, ct);
        return await DetailAsync(request.Id, ct);
    }

    public async Task<DataRequestCustomerLookupDto> LookupCustomerAsync(Guid actorId, string? email, string? ip, CancellationToken ct = default)
    {
        await access.RequireAsync(actorId, OpsCapability.HandleDataRequests, ct);
        if (string.IsNullOrWhiteSpace(email) || email.Length > 320)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.InvalidInput, "Vui lòng nhập email.");
        }

        var settings = (await config.GetAsync(ct)).Document.DataRequests;
        var customer = await requests.FindCustomerByEmailAsync(email, ct);

        // S7: đếm nguyên tử theo audit của chính lượt tra (security review PR #43). Audit không ghi gì về email; tìm thấy thì chỉ có id của khách.
        // Quá giới hạn thì không trả kết quả đã tra.
        var window = TimeSpan.FromHours(1);
        var counted = await requests.TryCountedAuditAsync(actorId, AuditEvents.OpsDataRequestCustomerLookup, clock.GetUtcNow() - window, settings.CustomerLookupsPerHour,
            () => audit.LogAsync(AuditEvents.OpsDataRequestCustomerLookup, actorId, ip, customer is null ? null : new { targetUserId = customer.UserId }, ct), ct);
        if (!counted.Allowed)
        {
            throw new TooManyRequestsException(DataRequestErrorCodes.LookupRateLimited, "Bạn đã tra cứu khách quá nhiều lần trong một giờ. Vui lòng thử lại sau.",
                (counted.OldestCounted ?? clock.GetUtcNow()) + window);
        }

        return customer is null
            ? throw new NotFoundException("Customer", "email")
            : new DataRequestCustomerLookupDto(customer.UserId, MaskEmail(customer.Email), customer.DeletionPending);
    }

    public async Task<OpsDataRequestDetailDto> ClaimAsync(Guid actorId, Guid id, string? ip, CancellationToken ct = default)
    {
        var actor = await access.RequireAsync(actorId, OpsCapability.HandleDataRequests, ct);
        var request = await OpenRequestAsync(id, ct);
        if (request.AssigneeUserId is not null)
        {
            throw new ConflictException(DataRequestErrorCodes.AlreadyAssigned, "Yêu cầu này đã có người phụ trách.");
        }

        if (request.UserId == actor.Id)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.OwnRequest, "Không xử lý yêu cầu của chính mình.");
        }

        var now = clock.GetUtcNow();
        request.AssigneeUserId = actor.Id;
        request.UpdatedAt = now;
        requests.AddEvent(DataSubjectRequestLedger.Event(request.Id, DataSubjectRequestEventKind.Claimed, actor.Id, now, null));
        await requests.SaveChangesAsync(ct);   // xmin: hai người nhận cùng lúc thì người sau nhận 409
        await audit.LogAsync(AuditEvents.OpsDataRequestClaimed, actor.Id, ip, new { requestId = id }, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<OpsDataRequestDetailDto> AssignAsync(Guid actorId, Guid id, Guid assigneeUserId, string? ip, CancellationToken ct = default)
    {
        var actor = await access.RequireAsync(actorId, OpsCapability.ViewDataRequestCompliance, ct);
        var request = await OpenRequestAsync(id, ct);
        var assignee = await users.GetByIdAsync(assigneeUserId, ct);
        if (assignee is null || assignee.IsLocked || !assignee.Role.IsInternal() || assignee.Id == request.UserId
            || !await access.HasAsync(assignee.Role, OpsCapability.HandleDataRequests, ct))
        {
            throw new BusinessRuleException(DataRequestErrorCodes.InvalidAssignee, "Chỉ giao được cho nhân viên có quyền xử lý yêu cầu dữ liệu.");
        }

        var now = clock.GetUtcNow();
        var previous = request.AssigneeUserId;
        request.AssigneeUserId = assignee.Id;
        request.UpdatedAt = now;
        requests.AddEvent(DataSubjectRequestLedger.Event(request.Id, DataSubjectRequestEventKind.Assigned, actor.Id, now, new { from = previous, to = assignee.Id }));
        await requests.SaveChangesAsync(ct);
        await audit.LogAsync(AuditEvents.OpsDataRequestAssigned, actor.Id, ip, new { requestId = id, from = previous, to = assignee.Id }, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<OpsDataRequestDetailDto> AcknowledgeAsync(Guid actorId, Guid id, string? ip, CancellationToken ct = default)
    {
        var (actor, request) = await AssignedOpenRequestAsync(actorId, id, ct);
        if (request.AckDueAt is null || request.AcknowledgedAt is not null)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.NotTracked, "Yêu cầu này không còn chờ tiếp nhận.");
        }

        var now = clock.GetUtcNow();
        request.AcknowledgedAt = now;
        request.UpdatedAt = now;
        requests.AddEvent(DataSubjectRequestLedger.Event(request.Id, DataSubjectRequestEventKind.Acknowledged, actor.Id, now, null));
        await requests.SaveChangesAsync(ct);
        await audit.LogAsync(AuditEvents.OpsDataRequestAcknowledged, actor.Id, ip, new { requestId = id }, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<OpsDataRequestDetailDto> ChangeTypeAsync(Guid actorId, Guid id, string? type, string? ip, CancellationToken ct = default)
    {
        var (actor, request) = await AssignedOpenRequestAsync(actorId, id, ct);
        var newType = DataRequestNames.Parse<DataSubjectRequestType>(type, "type");
        if (request.DeletionRequestId is not null || request.ExportId is not null)
        {
            // Review PR #43 (6): đổi loại một dòng đã gắn yêu cầu xoá / gói xuất rồi "complete" từng đóng tay được một yêu cầu xoá chưa xong.
            throw Linked();
        }

        if (request.Source is not (DataSubjectRequestSource.Ticket or DataSubjectRequestSource.Staff) || request.AcknowledgedAt is not null || newType == request.Type)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.TypeLocked, "Chỉ đổi loại được với yêu cầu tạo tay hoặc từ ticket, chưa tiếp nhận.");
        }

        await EnsureNoOpenDuplicateAsync(request.UserId, newType, ct);
        var snapshot = await config.GetAsync(ct);
        var rule = DataRequestSchedule.RuleFor(newType, snapshot.Document.DataRequests.Deadlines);
        var now = clock.GetUtcNow();
        var oldType = request.Type;
        var oldDue = request.CompleteDueAt;
        request.Type = newType;
        request.CompleteDueAt = LegalDeadlineCalculator.Due(request.ReceivedAt, rule, snapshot.Document.DataRequests);
        request.RuleSnapshot = DataRequestSchedule.Snapshot(newType, rule, snapshot.Document.DataRequests.Deadlines.Acknowledge, snapshot.Version);
        request.UpdatedAt = now;
        requests.AddEvent(DataSubjectRequestLedger.Event(request.Id, DataSubjectRequestEventKind.TypeChanged, actor.Id, now,
            new { from = DataRequestNames.Of(oldType), to = DataRequestNames.Of(newType), fromDue = oldDue, toDue = request.CompleteDueAt }));
        await requests.SaveChangesAsync(ct);
        await audit.LogAsync(AuditEvents.OpsDataRequestTypeChanged, actor.Id, ip,
            new { requestId = id, from = DataRequestNames.Of(oldType), to = DataRequestNames.Of(newType) }, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<OpsDataRequestDetailDto> CompleteAsync(Guid actorId, Guid id, string? ip, CancellationToken ct = default)
    {
        var (actor, request) = await AssignedOpenRequestAsync(actorId, id, ct);
        if (request.DeletionRequestId is not null || request.ExportId is not null)
        {
            throw Linked();   // dòng gắn yêu cầu xoá / gói xuất chỉ đóng tự động (hoặc bị từ chối khi gói hỏng)
        }

        if (request.Type != DataSubjectRequestType.Other)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.ClosedAutomatically,
                "Yêu cầu cung cấp hoặc xoá dữ liệu tự đóng khi gói sẵn sàng hoặc khi xoá xong; chỉ từ chối được.");
        }

        await CloseAsync(actor.Id, request, DataSubjectRequestStatus.Completed, DataSubjectRequestOutcome.Fulfilled, ct);
        await audit.LogAsync(AuditEvents.OpsDataRequestCompleted, actor.Id, ip, new { requestId = id, outcome = DataRequestNames.Of(DataSubjectRequestOutcome.Fulfilled) }, ct);
        return await DetailAsync(id, ct);
    }

    public async Task<OpsDataRequestDetailDto> RejectAsync(Guid actorId, Guid id, string? outcome, string? ip, CancellationToken ct = default)
    {
        var (actor, request) = await AssignedOpenRequestAsync(actorId, id, ct);
        var parsed = DataRequestNames.Parse<DataSubjectRequestOutcome>(outcome, "outcome");
        if (!RejectOutcomes.Contains(parsed))
        {
            throw new BusinessRuleException(DataRequestErrorCodes.InvalidInput, "Kết quả từ chối không hợp lệ.");
        }

        await EnsureRejectableLinkAsync(request, parsed, ct);

        var status = parsed == DataSubjectRequestOutcome.CustomerWithdrew ? DataSubjectRequestStatus.Withdrawn : DataSubjectRequestStatus.Rejected;
        await CloseAsync(actor.Id, request, status, parsed, ct);
        await audit.LogAsync(AuditEvents.OpsDataRequestRejected, actor.Id, ip, new { requestId = id, outcome = DataRequestNames.Of(parsed) }, ct);
        return await DetailAsync(id, ct);
    }

    /// <summary>
    /// Yêu cầu xoá còn pending (chỉ dừng qua đề xuất huỷ, duyệt hai người) hoặc gói đang chạy: không từ chối được. Gói đã hỏng hẳn (Failed, hoặc Expired
    /// chưa từng Ready): chỉ cho từ chối vì khách rút hoặc trùng, để dòng không mở mãi và nhắc quá hạn mãi khi khách không xuất lại.
    /// </summary>
    private async Task EnsureRejectableLinkAsync(DataSubjectRequest request, DataSubjectRequestOutcome outcome, CancellationToken ct)
    {
        var state = await requests.GetLinkStateAsync(request, ct);
        if (state == DataRequestLinkState.InProgress
            || (state == DataRequestLinkState.ExportFailed && outcome is not (DataSubjectRequestOutcome.CustomerWithdrew or DataSubjectRequestOutcome.Duplicate)))
        {
            throw Linked();
        }
    }

    private static ConflictException Linked()
        => new(DataRequestErrorCodes.Linked, "Yêu cầu này đang gắn với yêu cầu xoá hoặc gói dữ liệu chưa xong; nó tự đóng khi việc đó xong, hoặc dừng qua đề xuất huỷ yêu cầu xoá.");

    private async Task CloseAsync(Guid actorId, DataSubjectRequest request, DataSubjectRequestStatus status, DataSubjectRequestOutcome outcome, CancellationToken ct)
    {
        var now = clock.GetUtcNow();
        request.Status = status;
        request.Outcome = outcome;
        request.CompletedAt = now;
        request.AcknowledgedAt ??= now;   // đóng là đã trả lời khách
        request.UpdatedAt = now;
        var kind = status == DataSubjectRequestStatus.Completed ? DataSubjectRequestEventKind.Completed
            : status == DataSubjectRequestStatus.Withdrawn ? DataSubjectRequestEventKind.Withdrawn : DataSubjectRequestEventKind.Rejected;
        requests.AddEvent(DataSubjectRequestLedger.Event(request.Id, kind, actorId, now, new { outcome = DataRequestNames.Of(outcome) }));
        await requests.SaveChangesAsync(ct);
    }

    private async Task<(DateTimeOffset ReceivedAt, Guid? CustomerId, Guid? TicketId)> ResolveOriginAsync(CreateOpsDataRequest input, DateTimeOffset now, CancellationToken ct)
    {
        if (input.TicketId is { } ticketId)
        {
            var ticket = await support.GetByIdAsync(ticketId, ct) ?? throw new NotFoundException("SupportTicket", ticketId);
            return (ticket.CreatedAt, ticket.RequesterUserId, ticket.Id);
        }

        if (input.ReceivedAt is not { } receivedAt || receivedAt > now || receivedAt < now.AddDays(-MaxReceivedDaysAgo))
        {
            throw new BusinessRuleException(DataRequestErrorCodes.InvalidInput, $"Thời điểm nhận phải trong {MaxReceivedDaysAgo} ngày qua và không ở tương lai.");
        }

        if (input.CustomerUserId is { } customerId && await requests.FindCustomerAsync(customerId, ct) is null)
        {
            throw new BusinessRuleException(DataRequestErrorCodes.InvalidCustomer, "Không tìm thấy tài khoản khách này.");
        }

        return (receivedAt.ToUniversalTime(), input.CustomerUserId, null);
    }

    private async Task EnsureNoOpenDuplicateAsync(Guid? customerId, DataSubjectRequestType type, CancellationToken ct)
    {
        // Một dòng mở mỗi loại mỗi khách, kể cả "other" (security review PR #43, Issue 4): nhân viên xử lý nhiều việc của cùng khách trên một dòng.
        if (customerId is { } id && await requests.FindOpenAsync(id, type, ct) is { } open)
        {
            throw new ConflictException(DataRequestErrorCodes.AlreadyOpen, $"Khách đã có yêu cầu cùng loại đang mở ({open.Id}).");
        }
    }

    /// <summary>
    /// PR #43 [P2] (2): dòng tạo kèm <c>ticketId</c> có nguồn <c>ticket</c>, nên cùng chịu chỉ mục "một dòng mở nguồn ticket mỗi khách". Khách đã có dòng
    /// như vậy thì trả 409 kèm id dòng đó (nhân viên dùng dòng có sẵn: đổi loại, xử lý) thay vì để lần lưu ném lỗi thành 500.
    /// </summary>
    private async Task EnsureNoOpenTicketRowAsync(Guid? customerId, Guid? ticketId, CancellationToken ct)
    {
        if (ticketId is not null && customerId is { } id && await requests.FindOpenFromTicketAsync(id, ct) is { } open)
        {
            throw OpenTicketRowExists(open.Id);
        }
    }

    /// <summary>Hai yêu cầu cùng lúc vẫn có thể chạm chỉ mục: đổi lỗi lưu đó thành cùng 409.</summary>
    private async Task SaveNewStaffRequestAsync(Guid requestId, Guid? customerId, Guid actorId, DateTimeOffset now, CancellationToken ct)
    {
        var limit = (await config.GetAsync(ct)).Document.DataRequests.StaffCreatesPerHour;
        var window = TimeSpan.FromHours(1);
        CountedAuditResult saved;
        try
        {
            saved = await requests.TrySaveStaffCreatedAsync(actorId, now - window, limit, ct);
        }
        catch (Exception ex) when (requests.IsDuplicateOpenTicketRow(ex))
        {
            var open = customerId is { } id ? await requests.FindOpenFromTicketAsync(id, ct) : null;
            throw OpenTicketRowExists(open?.Id);
        }

        if (!saved.Allowed)
        {
            requests.DiscardPending(requestId);
            throw new TooManyRequestsException(DataRequestErrorCodes.CreateRateLimited, "Bạn đã tạo quá nhiều yêu cầu trong một giờ. Vui lòng thử lại sau.",
                (saved.OldestCounted ?? now) + window);
        }
    }

    private static ConflictException OpenTicketRowExists(Guid? existingId)
        => new(DataRequestErrorCodes.AlreadyOpen, $"Khách đã có yêu cầu đang mở từ ticket ({existingId}); xử lý trên yêu cầu đó (có thể đổi loại khi chưa tiếp nhận).");

    /// <summary>Yêu cầu nhân viên tạo: theo dõi mốc tiếp nhận, người tạo là người phụ trách.</summary>
    private async Task<DataSubjectRequest> NewStaffRequestAsync(DataSubjectRequestType type, DateTimeOffset receivedAt, Guid? customerId, Guid? ticketId,
        Guid actorId, DateTimeOffset now, CancellationToken ct)
    {
        var snapshot = await config.GetAsync(ct);
        var settings = snapshot.Document.DataRequests;
        var rule = DataRequestSchedule.RuleFor(type, settings.Deadlines);
        return new DataSubjectRequest
        {
            Id = Guid.NewGuid(),
            UserId = customerId,
            Type = type,
            Source = ticketId is null ? DataSubjectRequestSource.Staff : DataSubjectRequestSource.Ticket,
            Status = DataSubjectRequestStatus.Open,
            ReceivedAt = receivedAt,
            AckDueAt = LegalDeadlineCalculator.Due(receivedAt, settings.Deadlines.Acknowledge, settings),
            CompleteDueAt = LegalDeadlineCalculator.Due(receivedAt, rule, settings),
            RuleSnapshot = DataRequestSchedule.Snapshot(type, rule, settings.Deadlines.Acknowledge, snapshot.Version),
            AssigneeUserId = actorId,
            CreatedByUserId = actorId,
            TicketId = ticketId,
            CreatedAt = now,
            UpdatedAt = now,
        };
    }

    private async Task<DataSubjectRequest> OpenRequestAsync(Guid id, CancellationToken ct)
    {
        var request = await requests.GetAsync(id, ct) ?? throw new NotFoundException("DataSubjectRequest", id);
        return request.Status == DataSubjectRequestStatus.Open
            ? request
            : throw new BusinessRuleException(DataRequestErrorCodes.NotOpen, "Yêu cầu này đã đóng.");
    }

    private async Task<(User Actor, DataSubjectRequest Request)> AssignedOpenRequestAsync(Guid actorId, Guid id, CancellationToken ct)
    {
        var actor = await access.RequireAsync(actorId, OpsCapability.HandleDataRequests, ct);
        var request = await OpenRequestAsync(id, ct);
        return request.AssigneeUserId == actor.Id
            ? (actor, request)
            : throw new BusinessRuleException(DataRequestErrorCodes.NotAssignee, "Chỉ người phụ trách mới làm được việc này. Hãy nhận yêu cầu trước.");
    }

    private async Task<OpsDataRequestDetailDto> DetailAsync(Guid id, CancellationToken ct)
    {
        var row = await requests.GetRowAsync(id, ct) ?? throw new NotFoundException("DataSubjectRequest", id);
        var settings = (await config.GetAsync(ct)).Document.DataRequests;
        var events = await requests.GetEventsAsync(id, ct);
        var scheduled = row.Request.DeletionRequestId is { } deletionId ? await requests.GetScheduledHardDeleteAtAsync(deletionId, ct) : null;
        return new OpsDataRequestDetailDto(
            ToDto(row, clock.GetUtcNow(), settings.DueSoonHours),
            JsonDocument.Parse(row.Request.RuleSnapshot).RootElement.Clone(),
            scheduled,
            events.Select(e => new OpsDataRequestEventDto(DataRequestNames.Of(e.Kind), e.ActorUserId, e.At,
                e.Detail is null ? null : JsonDocument.Parse(e.Detail).RootElement.Clone())).ToList());
    }

    internal static OpsDataRequestDto ToDto(DataSubjectRequestRow row, DateTimeOffset now, int dueSoonHours)
    {
        var r = row.Request;
        var (overdue, dueSoon) = DataRequestDueState.Of(r, now, dueSoonHours);
        var customer = r.UserId is null
            ? new OpsDataRequestCustomerDto(null, null, false, false)
            : row.CustomerEmail is null
                ? new OpsDataRequestCustomerDto(r.UserId, null, false, true)
                : new OpsDataRequestCustomerDto(r.UserId, MaskEmail(row.CustomerEmail), row.CustomerDeletionPending, false);
        return new OpsDataRequestDto(r.Id, DataRequestNames.Of(r.Type), DataRequestNames.Of(r.Source), DataRequestNames.Of(r.Status),
            r.Outcome is { } outcome ? DataRequestNames.Of(outcome) : null, r.ReceivedAt, r.AckDueAt, r.AcknowledgedAt, r.CompleteDueAt, r.CompletedAt,
            r.AssigneeUserId is { } assignee ? new OpsDataRequestAssigneeDto(assignee, row.AssigneeName) : null, customer, r.TicketId, overdue, dueSoon);
    }

    private static string MaskEmail(string email) => OpsUserService.MaskEmail(email);
}

/// <summary>Trạng thái hạn của một yêu cầu đang mở (hàm thuần, dùng chung cho hàng chờ và cảnh báo).</summary>
public static class DataRequestDueState
{
    public static (bool Overdue, bool DueSoon) Of(DataSubjectRequest r, DateTimeOffset now, int dueSoonHours)
    {
        if (r.Status != DataSubjectRequestStatus.Open)
        {
            return (false, false);
        }

        var ackPending = r.AckDueAt is not null && r.AcknowledgedAt is null;
        var overdue = r.CompleteDueAt < now || (ackPending && r.AckDueAt < now);
        var soon = now.AddHours(dueSoonHours);
        var dueSoon = !overdue && (r.CompleteDueAt <= soon || (ackPending && r.AckDueAt <= soon));
        return (overdue, dueSoon);
    }
}
