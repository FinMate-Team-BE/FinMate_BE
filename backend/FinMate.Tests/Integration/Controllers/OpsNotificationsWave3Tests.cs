using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Monitoring;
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
/// Đợt 3 của rà soát thông báo (2026-12-04): đánh giá thấp, sự cố đã khắc phục, bật bảo trì.
/// (Đơn đăng ký cần kiểm tra được kiểm ở <c>SubscriptionsTests</c>.)
/// </summary>
[Collection("Integration")]
public class OpsNotificationsWave3Tests : IClassFixture<AuthApiFactory>, IAsyncLifetime
{
    private const string Notifications = "/api/v1/ops/notifications";
    private const string Ops = "/api/v1/ops/tickets";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthApiFactory _factory;
    private readonly HttpClient _client;

    public OpsNotificationsWave3Tests(AuthApiFactory factory)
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

    [Theory]
    [InlineData("order_needs_review")]
    [InlineData("incident_resolved")]
    [InlineData("maintenance_on")]
    [InlineData("low_rating")]
    public void TheNewTypesAreKnown_AndFitTheColumn(string name)
    {
        OpsNotificationTypes.IsKnown(name).Should().BeTrue();
        name.Length.Should().BeLessThanOrEqualTo(30);
    }

    private async Task<Guid> ResolvedTicketAsync(Account customer)
    {
        var staff = await AccountAsync(UserRole.Staff);
        var manager = await AccountAsync(UserRole.OpsManager);
        var ticket = await TicketAsync(customer);
        (await SendAsync(HttpMethod.Post, $"{Ops}/{ticket}/claim", staff.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await SendAsync(HttpMethod.Patch, $"{Ops}/{ticket}/status", manager.Token, new { status = "Resolved" })).StatusCode.Should().Be(HttpStatusCode.OK);
        return ticket;
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(3, false)]
    [InlineData(5, false)]
    public async Task OnlyOneOrTwoStarsTellTheManagers(int rating, bool expected)
    {
        var manager = await AccountAsync(UserRole.OpsManager);
        var staff = await AccountAsync(UserRole.Staff);
        var customer = await AccountAsync(UserRole.User);
        var ticket = await ResolvedTicketAsync(customer);
        await MarkAllReadAsync(manager);

        (await SendAsync(HttpMethod.Post, $"/api/v1/support/tickets/{ticket}/rating", customer.Token, new { rating })).StatusCode.Should().Be(HttpStatusCode.OK);

        var item = For(await ListAsync(manager), "low_rating", ticket);
        (item is not null).Should().Be(expected);
        if (expected)
        {
            item!.Value.GetProperty("body").GetString().Should().Contain($"{rating} sao");
        }

        For(await ListAsync(staff), "low_rating", ticket).Should().BeNull("Staff không có quyền điều phối ca");
    }

    [Fact]
    public async Task AResolvedIncidentRingsTheBellOfThoseWhoMonitor_NotStaff()
    {
        var manager = await AccountAsync(UserRole.OpsManager);
        var staff = await AccountAsync(UserRole.Staff);
        var incident = new OpsIncident
        {
            Id = Guid.NewGuid(), Fingerprint = $"t:{Guid.NewGuid():N}", Source = IncidentSource.AppError, Service = "backend",
            Severity = IncidentSeverity.High, Status = IncidentStatus.Resolved, Title = "Lỗi thử", OccurrenceCount = 3,
            FirstSeenAt = DateTimeOffset.UtcNow.AddMinutes(-30), LastSeenAt = DateTimeOffset.UtcNow.AddMinutes(-20),
            ResolvedAt = DateTimeOffset.UtcNow.AddMinutes(-5), LastNotifiedAt = DateTimeOffset.UtcNow.AddMinutes(-25), NotificationCount = 1,
        };
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            db.OpsIncidents.Add(incident);
            await db.SaveChangesAsync();
            await scope.ServiceProvider.GetRequiredService<IIncidentNotifier>().SendDueAsync(new MonitoringSettings(), DateTimeOffset.UtcNow);
        }

        For(await ListAsync(manager), "incident_resolved", incident.Id).Should().NotBeNull();
        For(await ListAsync(staff), "incident_resolved", incident.Id).Should().BeNull();
    }

    [Fact]
    public async Task TurningMaintenanceOn_TellsTheOtherAdmins_AndTurningItOffDoesNot()
    {
        var actor = await AccountAsync(UserRole.Admin);
        var other = await AccountAsync(UserRole.Admin);
        var manager = await AccountAsync(UserRole.OpsManager);
        await MarkAllReadAsync(other);

        async Task SetAsync(bool enabled)
        {
            var current = await DataAsync(await SendAsync(HttpMethod.Get, "/api/v1/admin/system-config", actor.Token));
            var content = JsonNode.Parse(current.GetProperty("content").GetRawText())!;
            content["maintenance"]!["enabled"] = enabled;
            (await SendAsync(HttpMethod.Put, "/api/v1/admin/system-config", actor.Token,
                new { expectedVersion = current.GetProperty("version").GetInt32(), content, note = "thử bảo trì" })).StatusCode.Should().Be(HttpStatusCode.OK);
        }

        await SetAsync(false); // đảm bảo trạng thái đầu là tắt
        await MarkAllReadAsync(other);
        await SetAsync(true);

        var items = (await ListAsync(other)).Where(i => i.GetProperty("type").GetString() == "maintenance_on").ToList();
        items.Should().ContainSingle();
        (await ListAsync(actor)).Should().NotContain(i => i.GetProperty("type").GetString() == "maintenance_on" && i.GetProperty("readAt").ValueKind == JsonValueKind.Null);
        (await ListAsync(manager)).Should().NotContain(i => i.GetProperty("type").GetString() == "maintenance_on");

        await MarkAllReadAsync(other);
        await SetAsync(false);
        (await ListAsync(other)).Should().NotContain(i => i.GetProperty("type").GetString() == "maintenance_on" && i.GetProperty("readAt").ValueKind == JsonValueKind.Null);
    }
}
