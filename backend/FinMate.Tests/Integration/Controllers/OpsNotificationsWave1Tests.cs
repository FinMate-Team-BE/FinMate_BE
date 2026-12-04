using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Đợt 1 của rà soát thông báo (2026-12-03): sáu việc trước đây im lặng nay có chuông: khách nhắn thêm, khách đổi quyền xem dữ liệu, ca trễ hạn,
/// nháp chờ duyệt, nháp có kết quả, khóa khẩn cấp. Mọi thông báo chỉ nói có việc, không mang chữ của khách.
/// </summary>
[Collection("Integration")]
public class OpsNotificationsWave1Tests : IClassFixture<AuthApiFactory>, IAsyncLifetime
{
    private const string Notifications = "/api/v1/ops/notifications";
    private const string Tickets = "/api/v1/support/tickets";
    private const string Ops = "/api/v1/ops/tickets";
    private const string CustomerSecret = "NoiDungBiMat-4417";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public OpsNotificationsWave1Tests(AuthApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private record Account(Guid Id, string Token);

    public Task InitializeAsync() => _factory.SetFeaturesAsync(groups: true, support: true);

    public Task DisposeAsync() => Task.CompletedTask;

    private async Task<Account> AccountAsync(UserRole role)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var user = new User { Id = Guid.NewGuid(), Email = $"{Guid.NewGuid():N}@finmate.local", DisplayName = "Người", Role = role, CreatedAt = now, UpdatedAt = now };
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return new Account(user.Id, scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(user));
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? payload = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload, options: JsonOptions);
        }

        return _client.SendAsync(request);
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(text);
        return JsonDocument.Parse(text).RootElement.GetProperty("data").Clone();
    }

    private async Task<Guid> TicketAsync(Account customer)
        => (await DataAsync(await SendAsync(HttpMethod.Post, Tickets, customer.Token,
            new CreateSupportTicketRequest(SupportTicketCategory.Security, CustomerSecret, CustomerSecret)))).GetProperty("ticket").GetProperty("id").GetGuid();

    private async Task ClaimAsync(Guid ticket, Account staff)
        => (await SendAsync(HttpMethod.Post, $"{Ops}/{ticket}/claim", staff.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

    private async Task<List<JsonElement>> ListAsync(Account who)
        => (await DataAsync(await SendAsync(HttpMethod.Get, $"{Notifications}?limit=100", who.Token))).EnumerateArray().ToList();

    private static JsonElement? For(IEnumerable<JsonElement> items, string type, Guid entityId)
        => items.Where(i => i.GetProperty("type").GetString() == type && i.GetProperty("relatedEntityId").GetGuid() == entityId)
            .Select(i => (JsonElement?)i).FirstOrDefault();

    private async Task MarkAllReadAsync(Account who)
        => (await SendAsync(HttpMethod.Post, $"{Notifications}/read-all", who.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

    private async Task SetTicketAsync(Guid ticketId, Action<SupportTicket> change)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var ticket = await db.SupportTickets.SingleAsync(t => t.Id == ticketId);
        change(ticket);
        await db.SaveChangesAsync();
    }

    private async Task BackdateOverdueNotificationsAsync(Guid ticketId)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        foreach (var n in await db.OpsNotifications.Where(n => n.RelatedEntityId == ticketId && n.Type == OpsNotificationType.TicketOverdue).ToListAsync())
        {
            n.CreatedAt = n.CreatedAt.AddHours(-2);
        }

        // Dấu "đã báo" của job (ops_notification_marks) mới là thứ quyết định báo lại hay không.
        foreach (var m in await db.OpsNotificationMarks.Where(m => m.EntityId == ticketId && m.Kind == OpsNotificationMarkKinds.TicketOverdue).ToListAsync())
        {
            m.MarkedAt = m.MarkedAt.AddHours(-2);
        }

        await db.SaveChangesAsync();
    }

    private async Task<int> RunOverdueAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<ISupportOverdueNotifier>().NotifyAsync(DateTimeOffset.UtcNow, CancellationToken.None);
    }

    // ------------------------------------------------------------------ tên loại

    [Theory]
    [InlineData("ticket_customer_reply")]
    [InlineData("access_request_decided")]
    [InlineData("ticket_overdue")]
    [InlineData("draft_pending_review")]
    [InlineData("draft_decided")]
    [InlineData("emergency_lock")]
    public void TheNewTypesAreKnown_AndFitTheColumn(string name)
    {
        OpsNotificationTypes.IsKnown(name).Should().BeTrue();
        name.Length.Should().BeLessThanOrEqualTo(30, "cột type dài 30 ký tự");
    }

    // ------------------------------------------------------------------ A1 khách nhắn thêm

    [Fact]
    public async Task ACustomerReplyReachesTheAssigneeOnly_AndCarriesNoCustomerText()
    {
        var assignee = await AccountAsync(UserRole.Staff);
        var bystander = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await ClaimAsync(ticket, assignee);
        await MarkAllReadAsync(assignee);

        (await SendAsync(HttpMethod.Post, $"{Tickets}/{ticket}/messages", customer.Token, new SupportMessageRequest(CustomerSecret))).StatusCode.Should().Be(HttpStatusCode.OK);

        var item = For(await ListAsync(assignee), "ticket_customer_reply", ticket);
        item.Should().NotBeNull();
        item!.Value.GetProperty("relatedEntityType").GetString().Should().Be("SupportTicket");
        item.Value.GetRawText().Should().NotContain(CustomerSecret).And.NotContain(customer.Id.ToString());
        For(await ListAsync(bystander), "ticket_customer_reply", ticket).Should().BeNull("ca đã có người phụ trách thì chỉ người đó được báo");
    }

    [Fact]
    public async Task ACustomerReplyOnAnUnassignedTicketReachesTheStaffWhoCanHandleIt()
    {
        var staff = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await MarkAllReadAsync(staff);

        await SendAsync(HttpMethod.Post, $"{Tickets}/{ticket}/messages", customer.Token, new SupportMessageRequest("thêm một ý"));

        For(await ListAsync(staff), "ticket_customer_reply", ticket).Should().NotBeNull();
    }

    [Fact]
    public async Task SeveralUnreadRepliesOnOneTicketStayOneLine()
    {
        var staff = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await ClaimAsync(ticket, staff);

        await SendAsync(HttpMethod.Post, $"{Tickets}/{ticket}/messages", customer.Token, new SupportMessageRequest("một"));
        await SendAsync(HttpMethod.Post, $"{Tickets}/{ticket}/messages", customer.Token, new SupportMessageRequest("hai"));

        (await ListAsync(staff)).Count(i => i.GetProperty("type").GetString() == "ticket_customer_reply" && i.GetProperty("relatedEntityId").GetGuid() == ticket)
            .Should().Be(1);
    }

    // ------------------------------------------------------------------ A2 khách đổi quyền xem dữ liệu

    [Fact]
    public async Task TheCustomerAnsweringADataRequestNotifiesTheAssignee_ForApproveDenyAndRevoke()
    {
        var staff = await AccountAsync(UserRole.Staff);
        var other = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await ClaimAsync(ticket, staff);
        await MarkAllReadAsync(staff);

        async Task<Guid> RequestAsync()
        {
            (await SendAsync(HttpMethod.Post, $"{Ops}/{ticket}/access-requests", staff.Token,
                new { scopes = new[] { "Accounts" }, reason = "kiểm tra" })).StatusCode.Should().Be(HttpStatusCode.OK);
            var list = (await DataAsync(await SendAsync(HttpMethod.Get, $"{Tickets}/{ticket}/access-requests", customer.Token))).EnumerateArray().ToList();
            return list.First(g => g.GetProperty("status").GetString() == "Pending").GetProperty("id").GetGuid();
        }

        async Task ExpectNotifiedAsync(string step)
        {
            For(await ListAsync(staff), "access_request_decided", ticket).Should().NotBeNull(step);
            await MarkAllReadAsync(staff);
        }

        var approved = await RequestAsync();
        (await SendAsync(HttpMethod.Post, $"{Tickets}/{ticket}/access-requests/{approved}/approve", customer.Token, new { })).StatusCode.Should().Be(HttpStatusCode.OK);
        await ExpectNotifiedAsync("đồng ý");

        (await SendAsync(HttpMethod.Post, $"{Tickets}/{ticket}/access-requests/{approved}/revoke", customer.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        await ExpectNotifiedAsync("thu hồi");

        var denied = await RequestAsync();
        (await SendAsync(HttpMethod.Post, $"{Tickets}/{ticket}/access-requests/{denied}/deny", customer.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        await ExpectNotifiedAsync("từ chối");

        For(await ListAsync(other), "access_request_decided", ticket).Should().BeNull("chỉ người phụ trách ca được báo");
    }

    // ------------------------------------------------------------------ A3 ca trễ hạn

    [Fact]
    public async Task AnOverdueAssignedTicketNotifiesTheAssigneeOnce_EvenAfterItWasRead()
    {
        var assignee = await AccountAsync(UserRole.Staff);
        var other = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await ClaimAsync(ticket, assignee);
        await MarkAllReadAsync(assignee);
        await MarkAllReadAsync(manager);
        await SetTicketAsync(ticket, t => { t.FirstRespondedAt = null; t.FirstResponseDueAt = DateTimeOffset.UtcNow.AddMinutes(-5); });

        (await RunOverdueAsync()).Should().BeGreaterThan(0);

        var item = For(await ListAsync(assignee), "ticket_overdue", ticket);
        item.Should().NotBeNull();
        item!.Value.GetRawText().Should().NotContain(CustomerSecret);
        For(await ListAsync(other), "ticket_overdue", ticket).Should().BeNull();
        For(await ListAsync(manager), "ticket_overdue", ticket).Should().BeNull("ca có người phụ trách thì không đổ lên Manager");

        // Chạy lại, kể cả khi đã đọc: không nhắc lại cùng một lần trễ.
        await MarkAllReadAsync(assignee);
        (await RunOverdueAsync()).Should().Be(0);
        (await ListAsync(assignee)).Where(i => i.GetProperty("type").GetString() == "ticket_overdue" && i.GetProperty("readAt").ValueKind == JsonValueKind.Null).Should().BeEmpty();
    }

    [Fact]
    public async Task ATicketThatLaterBreaksTheResolveDeadlineNotifiesAgain()
    {
        var assignee = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await ClaimAsync(ticket, assignee);
        await SetTicketAsync(ticket, t => { t.FirstRespondedAt = null; t.FirstResponseDueAt = DateTimeOffset.UtcNow.AddMinutes(-5); });
        await RunOverdueAsync();
        await MarkAllReadAsync(assignee);
        await BackdateOverdueNotificationsAsync(ticket); // trong thực tế hạn giải quyết cách hạn phản hồi đầu hàng giờ

        await SetTicketAsync(ticket, t => t.ResolveDueAt = DateTimeOffset.UtcNow.AddMinutes(-1));
        (await RunOverdueAsync()).Should().BeGreaterThan(0);

        For(await ListAsync(assignee), "ticket_overdue", ticket)!.Value.GetProperty("readAt").ValueKind.Should().Be(JsonValueKind.Null);
    }

    [Fact]
    public async Task AnOverdueTicketNobodyTookGoesToManagersNotToEveryStaff()
    {
        var staff = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await MarkAllReadAsync(staff);
        await MarkAllReadAsync(manager);
        await SetTicketAsync(ticket, t => t.FirstResponseDueAt = DateTimeOffset.UtcNow.AddMinutes(-5));

        await RunOverdueAsync();

        For(await ListAsync(manager), "ticket_overdue", ticket).Should().NotBeNull();
        For(await ListAsync(staff), "ticket_overdue", ticket).Should().BeNull();
    }

    [Fact]
    public async Task AResolvedOrClosedTicketIsNeverReportedOverdue()
    {
        var assignee = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await ClaimAsync(ticket, assignee);
        await MarkAllReadAsync(assignee);
        await SetTicketAsync(ticket, t => { t.Status = SupportTicketStatus.Resolved; t.ResolveDueAt = DateTimeOffset.UtcNow.AddHours(-3); });

        await RunOverdueAsync();

        For(await ListAsync(assignee), "ticket_overdue", ticket).Should().BeNull();
    }

    // ------------------------------------------------------------------ C1 khóa khẩn cấp

    [Fact]
    public async Task AnEmergencyLockTellsManagersAndAdmins_NotTheActorNorTheCustomer()
    {
        var staff = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        await ClaimAsync(ticket, staff);
        await MarkAllReadAsync(manager);
        await MarkAllReadAsync(staff);

        (await SendAsync(HttpMethod.Post, $"/api/v1/ops/users/{customer.Id}/emergency-lock", staff.Token, new { ticketId = ticket, reason = "nghi bị chiếm tài khoản" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var item = For(await ListAsync(manager), "emergency_lock", ticket);
        item.Should().NotBeNull();
        item!.Value.GetRawText().Should().NotContain("chiếm tài khoản").And.NotContain(customer.Id.ToString());
        For(await ListAsync(staff), "emergency_lock", ticket).Should().BeNull("người khóa không tự nhận");
    }

    // ------------------------------------------------------------------ B1, B2 nháp tham số dự báo

    [Fact]
    public async Task AForecastDraftSubmittedForReviewReachesManagers_AndTheDecisionReachesTheAuthor()
    {
        var author = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        await MarkAllReadAsync(manager);
        var draft = (await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/ops/forecast-config/drafts", author.Token,
            new { changes = new { forecast = new { historyWindowDays = 120 } }, reason = "kiểm thử thông báo" }))).GetProperty("id").GetGuid();
        For(await ListAsync(manager), "draft_pending_review", draft).Should().BeNull("bản nháp chưa gửi duyệt thì chưa báo");

        (await SendAsync(HttpMethod.Post, $"/api/v1/ops/forecast-config/drafts/{draft}/submit", author.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

        var pending = For(await ListAsync(manager), "draft_pending_review", draft);
        pending.Should().NotBeNull();
        pending!.Value.GetProperty("relatedEntityType").GetString().Should().Be("ForecastConfigDraft");
        For(await ListAsync(author), "draft_pending_review", draft).Should().BeNull("người gửi không tự nhận");

        (await SendAsync(HttpMethod.Post, $"/api/v1/ops/forecast-config/drafts/{draft}/reject", manager.Token, new { note = "chưa đủ căn cứ" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var decided = For(await ListAsync(author), "draft_decided", draft);
        decided.Should().NotBeNull();
        decided!.Value.GetRawText().Should().NotContain("chưa đủ căn cứ", "ghi chú từ chối là chuyện của màn duyệt");
    }

    // ------------------------------------------------------------------ B1, B2 giả định kinh tế

    [Fact]
    public async Task AnAssumptionDraftReachesManagers_AndTheApprovalReachesTheAuthor()
    {
        var author = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        await MarkAllReadAsync(manager);

        var id = (await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/admin/assumptions", author.Token, new
        {
            key = $"w1_{Guid.NewGuid():N}"[..20], rateBps = 350, unit = "percent_year", sourceName = "GSO", sourceUrl = "https://www.gso.gov.vn/", asOf = DateTimeOffset.UtcNow,
        }))).GetProperty("id").GetGuid();

        For(await ListAsync(manager), "draft_pending_review", id)!.Value.GetProperty("relatedEntityType").GetString().Should().Be("EconomicAssumption");
        For(await ListAsync(author), "draft_pending_review", id).Should().BeNull();

        (await SendAsync(HttpMethod.Post, $"/api/v1/admin/assumptions/{id}/approve", manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

        For(await ListAsync(author), "draft_decided", id).Should().NotBeNull();
    }
}
