using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Đợt 2 của rà soát thông báo (2026-12-04): ca chuyển cấp được Manager xử lý, nháp bị cũ, nháp điều khoản chờ xuất bản,
/// đổi quyền hạn nhân sự, đề xuất hỏng hoặc hết hạn. (Yêu cầu dữ liệu cá nhân sắp hạn nằm ở <c>DataRequestDeadlineAlertTests</c>.)
/// </summary>
[Collection("Integration")]
public class OpsNotificationsWave2Tests : IClassFixture<AuthApiFactory>, IAsyncLifetime
{
    private const string Notifications = "/api/v1/ops/notifications";
    private const string Ops = "/api/v1/ops/tickets";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public OpsNotificationsWave2Tests(AuthApiFactory factory)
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

    private async Task<List<JsonElement>> ListAsync(Account who)
        => (await DataAsync(await SendAsync(HttpMethod.Get, $"{Notifications}?limit=100", who.Token))).EnumerateArray().ToList();

    private static JsonElement? For(IEnumerable<JsonElement> items, string type, Guid entityId)
        => items.Where(i => i.GetProperty("type").GetString() == type && i.GetProperty("relatedEntityId").GetGuid() == entityId)
            .Select(i => (JsonElement?)i).FirstOrDefault();

    private async Task MarkAllReadAsync(Account who)
        => (await SendAsync(HttpMethod.Post, $"{Notifications}/read-all", who.Token)).StatusCode.Should().Be(HttpStatusCode.OK);

    private async Task<Guid> TicketAsync(Account customer)
        => (await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/support/tickets", customer.Token,
            new CreateSupportTicketRequest(SupportTicketCategory.Question, "Câu hỏi", "Nội dung")))).GetProperty("ticket").GetProperty("id").GetGuid();

    // ------------------------------------------------------------------ tên loại

    [Theory]
    [InlineData("ticket_escalation_handled")]
    [InlineData("draft_stale")]
    [InlineData("legal_draft_ready")]
    [InlineData("staff_access_changed")]
    [InlineData("approval_problem")]
    [InlineData("data_request_due")]
    public void TheNewTypesAreKnown_AndFitTheColumn(string name)
    {
        OpsNotificationTypes.IsKnown(name).Should().BeTrue();
        name.Length.Should().BeLessThanOrEqualTo(30);
    }

    // ------------------------------------------------------------------ ca chuyển cấp được xử lý

    [Fact]
    public async Task WhenAManagerHandlesAnEscalatedTicket_TheStaffWhoEscalatedIsTold()
    {
        var staff = await AccountAsync(UserRole.Staff);
        var other = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        (await SendAsync(HttpMethod.Post, $"{Ops}/{ticket}/claim", staff.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Post, $"{Ops}/{ticket}/escalate", staff.Token, new { note = "cần Manager xem" })).StatusCode.Should().Be(HttpStatusCode.OK);
        await MarkAllReadAsync(staff);

        (await SendAsync(HttpMethod.Patch, $"{Ops}/{ticket}/status", manager.Token, new { status = "Resolved" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var item = For(await ListAsync(staff), "ticket_escalation_handled", ticket);
        item.Should().NotBeNull();
        item!.Value.GetProperty("relatedEntityType").GetString().Should().Be("SupportTicket");
        For(await ListAsync(other), "ticket_escalation_handled", ticket).Should().BeNull();
        For(await ListAsync(manager), "ticket_escalation_handled", ticket).Should().BeNull("người xử lý không tự nhận");
    }

    [Fact]
    public async Task AStatusChangeOnATicketThatWasNotEscalatedDoesNotNotifyTheAssignee()
    {
        var staff = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await TicketAsync(customer);
        (await SendAsync(HttpMethod.Post, $"{Ops}/{ticket}/claim", staff.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        await MarkAllReadAsync(staff);

        (await SendAsync(HttpMethod.Patch, $"{Ops}/{ticket}/status", manager.Token, new { status = "WaitingCustomer" })).StatusCode.Should().Be(HttpStatusCode.OK);

        For(await ListAsync(staff), "ticket_escalation_handled", ticket).Should().BeNull();
    }

    // ------------------------------------------------------------------ nháp bị cũ

    private async Task<Guid> SubmittedDraftAsync(Account author, int days)
    {
        var draft = (await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/ops/forecast-config/drafts", author.Token,
            new { changes = new { forecast = new { historyWindowDays = days } }, reason = "kiểm thử thông báo cũ" }))).GetProperty("id").GetGuid();
        return draft;
    }

    [Fact]
    public async Task AnAdminSavingTheConfigTellsTheAuthorsOfOpenForecastDrafts()
    {
        var author = await AccountAsync(UserRole.Staff);
        var bystander = await AccountAsync(UserRole.Staff);
        var admin = await AccountAsync(UserRole.Admin);
        var draft = await SubmittedDraftAsync(author, 110);
        (await SendAsync(HttpMethod.Post, $"/api/v1/ops/forecast-config/drafts/{draft}/submit", author.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        await MarkAllReadAsync(author);

        var current = await DataAsync(await SendAsync(HttpMethod.Get, "/api/v1/admin/system-config", admin.Token));
        var content = JsonNode.Parse(current.GetProperty("content").GetRawText())!;
        content["features"]!["marketAlerts"] = !(content["features"]!["marketAlerts"]!.GetValue<bool>());
        (await SendAsync(HttpMethod.Put, "/api/v1/admin/system-config", admin.Token,
            new { expectedVersion = current.GetProperty("version").GetInt32(), content, note = "đổi cờ để kiểm thử" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var item = For(await ListAsync(author), "draft_stale", draft);
        item.Should().NotBeNull();
        item!.Value.GetProperty("relatedEntityType").GetString().Should().Be("ForecastConfigDraft");
        For(await ListAsync(bystander), "draft_stale", draft).Should().BeNull();

        // Mỗi lúc chỉ một bản chờ duyệt: dọn để không chặn các test khác dùng chung cơ sở dữ liệu.
        (await SendAsync(HttpMethod.Post, $"/api/v1/ops/forecast-config/drafts/{draft}/withdraw", author.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task ApprovingOneForecastDraftMakesTheOthersStale_AndTellsTheirAuthors()
    {
        var waiting = await AccountAsync(UserRole.Staff);
        var winner = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var older = await SubmittedDraftAsync(waiting, 95);
        var approved = await SubmittedDraftAsync(winner, 130);
        (await SendAsync(HttpMethod.Post, $"/api/v1/ops/forecast-config/drafts/{approved}/submit", winner.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        await MarkAllReadAsync(waiting);
        await MarkAllReadAsync(winner);

        (await SendAsync(HttpMethod.Post, $"/api/v1/ops/forecast-config/drafts/{approved}/approve", manager.Token, new { note = "ok" })).StatusCode.Should().Be(HttpStatusCode.OK);

        For(await ListAsync(waiting), "draft_stale", older).Should().NotBeNull();
        For(await ListAsync(winner), "draft_stale", approved).Should().BeNull("bản vừa được duyệt không bị cũ");
    }

    // ------------------------------------------------------------------ nháp điều khoản

    [Fact]
    public async Task AManagersLegalDraftTellsAdminsWhoAlonePublish_NotTheAuthor()
    {
        var manager = await AccountAsync(UserRole.OpsManager);
        var admin = await AccountAsync(UserRole.Admin);
        await MarkAllReadAsync(admin);
        var sections = new[] { new { title = "Điều 1", body = "Nội dung điều khoản dùng để kiểm thử thông báo." } };

        var saved = await DataAsync(await SendAsync(HttpMethod.Put, "/api/v1/ops/legal/draft", manager.Token,
            new { termsSections = sections, privacySections = sections, baseUpdatedAt = (DateTimeOffset?)null }));

        var items = await ListAsync(admin);
        var item = items.FirstOrDefault(i => i.GetProperty("type").GetString() == "legal_draft_ready");
        item.ValueKind.Should().Be(JsonValueKind.Object);
        item.GetProperty("relatedEntityType").GetString().Should().Be("LegalVersion");
        (await ListAsync(manager)).Should().NotContain(i => i.GetProperty("type").GetString() == "legal_draft_ready", "người soạn không tự nhận");
        saved.ValueKind.Should().Be(JsonValueKind.Object);
    }

    // ------------------------------------------------------------------ đổi quyền hạn nhân sự

    [Fact]
    public async Task ChangingAStaffRole_TellsTheOtherAdmins_NotTheActorNorTheTarget()
    {
        var actor = await AccountAsync(UserRole.Admin);
        var other = await AccountAsync(UserRole.Admin);
        var target = await AccountAsync(UserRole.Staff);
        await MarkAllReadAsync(other);

        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{target.Id}/role", actor.Token, new { role = "OpsManager", reason = "thăng chức" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var item = For(await ListAsync(other), "staff_access_changed", target.Id);
        item.Should().NotBeNull();
        item!.Value.GetRawText().Should().NotContain(target.Id.ToString().Replace("-", string.Empty), "không có email hay tên trong nội dung")
            .And.NotContain("finmate.local");
        For(await ListAsync(actor), "staff_access_changed", target.Id).Should().BeNull();
    }

    [Fact]
    public async Task PromotingACustomerToAdminIsReported()
    {
        var actor = await AccountAsync(UserRole.Admin);
        var other = await AccountAsync(UserRole.Admin);
        var customer = await AccountAsync(UserRole.User);
        await MarkAllReadAsync(other);

        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{customer.Id}/role", actor.Token, new { role = "Admin", reason = "thêm quản trị" })).StatusCode.Should().Be(HttpStatusCode.OK);

        For(await ListAsync(other), "staff_access_changed", customer.Id).Should().NotBeNull();
    }

    [Fact]
    public async Task LockingAStaffAccountIsReported_ButLockingACustomerIsNot()
    {
        var actor = await AccountAsync(UserRole.Admin);
        var other = await AccountAsync(UserRole.Admin);
        var staff = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        await MarkAllReadAsync(other);

        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{staff.Id}/lock", actor.Token, new { isLocked = true, reason = "nghỉ việc" })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{customer.Id}/lock", actor.Token, new { isLocked = true, reason = "vi phạm" })).StatusCode.Should().Be(HttpStatusCode.OK);

        var items = await ListAsync(other);
        For(items, "staff_access_changed", staff.Id).Should().NotBeNull();
        For(items, "staff_access_changed", customer.Id).Should().BeNull("khách bị khóa là việc thường ngày, không phải thay đổi quyền hạn nhân sự");
    }

    // ------------------------------------------------------------------ đề xuất hỏng hoặc hết hạn

    private async Task<Guid> ProposeUnlockAsync(Account proposer, Guid targetId)
        => (await DataAsync(await SendAsync(HttpMethod.Post, "/api/v1/ops/approvals", proposer.Token,
            new { type = "UnlockUser", targetId, reason = "khách đã xác minh" }))).GetProperty("id").GetGuid();

    [Fact]
    public async Task AnApprovalThatCannotBeExecuted_TellsTheProposer()
    {
        var proposer = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var admin = await AccountAsync(UserRole.Admin);
        var customer = await AccountAsync(UserRole.User);
        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{customer.Id}/lock", admin.Token, new { isLocked = true, reason = "thử" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var approval = await ProposeUnlockAsync(proposer, customer.Id);
        // Trong lúc chờ duyệt, tài khoản đã được mở khóa: việc duyệt xong không còn thực hiện được.
        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{customer.Id}/lock", admin.Token, new { isLocked = false, reason = "mở" })).StatusCode.Should().Be(HttpStatusCode.OK);
        await MarkAllReadAsync(proposer);

        var decided = await SendAsync(HttpMethod.Post, $"/api/v1/ops/approvals/{approval}/approve", manager.Token, new { note = "ok" });

        decided.IsSuccessStatusCode.Should().BeFalse();
        var item = For(await ListAsync(proposer), "approval_problem", approval);
        item.Should().NotBeNull();
        item!.Value.GetProperty("relatedEntityType").GetString().Should().Be("OpsApproval");
    }

    [Fact]
    public async Task AnApprovalNobodyDecidedInTimeNotifiesTheProposerAndTheDeciders_Once()
    {
        var proposer = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var admin = await AccountAsync(UserRole.Admin);
        var customer = await AccountAsync(UserRole.User);
        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{customer.Id}/lock", admin.Token, new { isLocked = true, reason = "thử" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var approval = await ProposeUnlockAsync(proposer, customer.Id);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            var row = await db.OpsApprovalRequests.SingleAsync(a => a.Id == approval);
            row.ExpiresAt = DateTimeOffset.UtcNow.AddMinutes(-5);
            await db.SaveChangesAsync();
        }

        await MarkAllReadAsync(proposer);
        await MarkAllReadAsync(manager);

        (await RunExpiryAsync()).Should().BeGreaterThan(0);

        For(await ListAsync(proposer), "approval_problem", approval).Should().NotBeNull();
        For(await ListAsync(manager), "approval_problem", approval).Should().NotBeNull("người có quyền duyệt cũng cần biết đề xuất bị bỏ quên");

        await MarkAllReadAsync(proposer);
        (await RunExpiryAsync()).Should().Be(0, "mỗi đề xuất chỉ báo hết hạn một lần");
    }

    [Fact]
    public async Task AnApprovalStillInTimeOrAlreadyDecidedIsNeverReportedExpired()
    {
        var proposer = await AccountAsync(UserRole.Staff);
        var admin = await AccountAsync(UserRole.Admin);
        var customer = await AccountAsync(UserRole.User);
        (await SendAsync(HttpMethod.Patch, $"/api/v1/admin/users/{customer.Id}/lock", admin.Token, new { isLocked = true, reason = "thử" })).StatusCode.Should().Be(HttpStatusCode.OK);
        var approval = await ProposeUnlockAsync(proposer, customer.Id);
        await MarkAllReadAsync(proposer);

        await RunExpiryAsync();

        For(await ListAsync(proposer), "approval_problem", approval).Should().BeNull();
    }

    private async Task<int> RunExpiryAsync()
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<IOpsApprovalExpiryNotifier>().NotifyAsync(DateTimeOffset.UtcNow, CancellationToken.None);
    }
}
