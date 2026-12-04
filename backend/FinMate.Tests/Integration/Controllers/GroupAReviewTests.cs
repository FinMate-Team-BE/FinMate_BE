using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Phase 106 (review PR #59, nhóm A): chuyển chủ / rời / xoá / đổi vai trò dưới khoá nhóm (G1, M3), danh sách nhóm khi thiếu quyền (G2),
/// mã tham gia theo vai trò (G3), gói dữ liệu không chứa id người khác (G4), email mời không mang tên nhóm ở tiêu đề (G5), preview không có số dư quỹ (M2).
/// </summary>
[Collection("Integration")]
public class GroupAReviewTests : IClassFixture<AuthApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private readonly AuthApiFactory _factory;
    private readonly SubjectCapturingEmailSender _email = new();
    private readonly HttpClient _client;

    public GroupAReviewTests(AuthApiFactory factory)
    {
        _factory = factory;
        _client = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IEmailSender>();
            s.AddSingleton<IEmailSender>(_email);
        })).CreateClient();
    }

    public Task InitializeAsync() => _factory.SetGroupFundsEnabledAsync(true);

    public Task DisposeAsync() => Task.CompletedTask;

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var o = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        o.Converters.Add(new JsonStringEnumConverter());
        return o;
    }

    private record Wrapper<T>(bool Success, T Data);
    private record AuthData(string AccessToken);
    private record MeData(Guid Id);
    private record IdData(Guid Id);
    private record InvitationData(string? Token);
    private record TestUser(Guid Id, string Email, string Token);
    private record CardData(long? FundBalanceCents, long? MonthlySpentCents, long? MonthlyBudgetCents, List<object> MemberPreview);
    private record GroupData(Guid Id, CardData? Card);

    // ---------- G1 + M3 ----------

    [Fact]
    public async Task TransferringToAMemberWhoLeavesAtTheSameTime_LeavesExactlyOneActiveOwner()
    {
        for (var round = 0; round < 8; round++)
        {
            var (owner, groupId) = await NewGroupAsync();
            var b = await JoinAsync(owner, groupId);

            await Task.WhenAll(
                SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/transfer-ownership", owner.Token, new { newOwnerUserId = b.Id }),
                SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/leave", b.Token));

            (await ActiveOwnersAsync(groupId)).Should().Be(1, $"vòng {round}: nhóm luôn có đúng một chủ đang hoạt động");
        }
    }

    [Fact]
    public async Task TwoOwnershipTransfersAtOnce_OneSucceeds_TheOtherGets409()
    {
        for (var round = 0; round < 5; round++)
        {
            var (owner, groupId) = await NewGroupAsync();
            var b = await JoinAsync(owner, groupId);
            var c = await JoinAsync(owner, groupId);

            var responses = await Task.WhenAll(
                SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/transfer-ownership", owner.Token, new { newOwnerUserId = b.Id }),
                SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/transfer-ownership", owner.Token, new { newOwnerUserId = c.Id }));

            responses.Select(r => (int)r.StatusCode).Order().Should().Equal([204, 409], $"vòng {round}");
            (await ActiveOwnersAsync(groupId)).Should().Be(1);
        }
    }

    // ---------- G2 ----------

    [Fact]
    public async Task WithoutViewOverviewInOneGroup_TheListStillLoads_AndThatCardHasNoNumbers()
    {
        var (owner, x) = await NewGroupAsync();
        var member = await JoinAsync(owner, x);
        await ReadAsync<object>(HttpMethod.Patch, $"/api/v1/groups/{x}/members/{member.Id}", owner.Token, new { revokedPermissions = new[] { "ViewOverview" } });
        var y = await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/groups", member.Token, new { name = "Y", type = "Friends" });

        var list = await ReadAsync<List<GroupData>>(HttpMethod.Get, "/api/v1/groups", member.Token);

        var restricted = list.Single(g => g.Id == x).Card!;
        restricted.MonthlySpentCents.Should().BeNull();
        restricted.FundBalanceCents.Should().BeNull();
        restricted.MonthlyBudgetCents.Should().BeNull();
        restricted.MemberPreview.Should().BeEmpty();
        var full = list.Single(g => g.Id == y.Id).Card!;
        full.MonthlySpentCents.Should().Be(0);
        full.MemberPreview.Should().HaveCount(1);
    }

    // ---------- G3 ----------

    [Fact]
    public async Task OnlyRolesAboveMemberReachTheJoinCode()
    {
        var (owner, groupId) = await NewGroupAsync();
        var viewer = await JoinAsync(owner, groupId, "Viewer");
        var manager = await JoinAsync(owner, groupId, "Manager");
        await ReadAsync<object>(HttpMethod.Patch, $"/api/v1/groups/{groupId}/members/{viewer.Id}", owner.Token, new { grantedPermissions = new[] { "InviteMembers" } });

        var link = $"/api/v1/groups/{groupId}/join-link";
        (await SendAsync(HttpMethod.Get, link, viewer.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Post, $"{link}/reset", viewer.Token)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Put, link, viewer.Token, new { enabled = false })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await SendAsync(HttpMethod.Get, link, manager.Token)).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---------- G4 ----------

    [Fact]
    public async Task TheOwnersDataPackageCarriesNoOtherMembersUserIds()
    {
        var (owner, groupId) = await NewGroupAsync();
        var removed = await JoinAsync(owner, groupId);
        var changed = await JoinAsync(owner, groupId);
        var heir = await JoinAsync(owner, groupId);
        await ReadAsync<object>(HttpMethod.Patch, $"/api/v1/groups/{groupId}/members/{changed.Id}", owner.Token, new { role = "Viewer" });
        (await SendAsync(HttpMethod.Delete, $"/api/v1/groups/{groupId}/members/{removed.Id}", owner.Token)).IsSuccessStatusCode.Should().BeTrue();
        (await SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/transfer-ownership", owner.Token, new { newOwnerUserId = heir.Id })).IsSuccessStatusCode.Should().BeTrue();

        var json = await GroupsSectionAsync(owner.Id);

        json.Should().NotContain(removed.Id.ToString()).And.NotContain(changed.Id.ToString()).And.NotContain(heir.Id.ToString());
        json.Should().Contain("MemberRemoved").And.Contain("OwnershipTransferred");
        var myInvitations = await WithDbAsync(db => db.GroupInvitations.Where(i => i.GroupId == groupId && i.CreatedByUserId == owner.Id).Select(i => i.Id).ToListAsync());
        myInvitations.Should().HaveCount(3);
        myInvitations.Should().AllSatisfy(id => json.Should().Contain(id.ToString(), "id lời mời của chính người xuất vẫn giữ"));
    }

    // ---------- G5 ----------

    [Fact]
    public async Task TheInvitationEmailSubjectDoesNotNameTheGroup()
    {
        var (owner, groupId) = await NewGroupAsync("Nhóm Bí Mật Của Lan");
        var email = $"{Guid.NewGuid():N}@finmate.local";

        await ReadAsync<object>(HttpMethod.Post, $"/api/v1/groups/{groupId}/invitations", owner.Token, new { role = "Member", email });

        var (subject, body) = _email.For(email);
        subject.Should().NotContain("Nhóm Bí Mật Của Lan");
        body.Should().Contain("Nhóm Bí Mật Của Lan", "tên nhóm vẫn ở trong nội dung thư");
    }

    // ---------- M2 ----------

    [Fact]
    public async Task ThePreviewCarriesNoFundBalance()
    {
        var (owner, groupId) = await NewGroupAsync();
        var fund = await ReadAsync<IdData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/funds", owner.Token, new { name = "Quỹ" });
        await ReadAsync<object>(HttpMethod.Post, $"/api/v1/groups/{groupId}/funds/{fund.Id}/entries", owner.Token, new { kind = "Contribution", amountCents = 3_000_000L });
        var token = (await ReadAsync<InvitationData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/invitations", owner.Token, new { role = "Member" })).Token;
        var invitee = await NewUserAsync();

        var response = await SendAsync(HttpMethod.Post, "/api/v1/group-invitations/preview", invitee.Token, new { token });

        response.IsSuccessStatusCode.Should().BeTrue();
        var raw = await response.Content.ReadAsStringAsync();
        raw.Should().NotContainEquivalentOf("fundBalance");
        raw.Should().Contain("groupName").And.Contain("memberCount");
    }

    // ---------- helpers ----------

    private Task<int> ActiveOwnersAsync(Guid groupId) => WithDbAsync(db =>
        db.GroupMembers.CountAsync(m => m.GroupId == groupId && m.LeftAt == null && m.Role == GroupRole.Owner));

    private async Task<string> GroupsSectionAsync(Guid userId)
    {
        using var scope = _factory.Services.CreateScope();
        var reader = scope.ServiceProvider.GetRequiredService<FinMate.Application.DataExport.Package.IPersonalDataReader>();
        var sections = await reader.ReadSectionsAsync(userId, CancellationToken.None);
        var groups = sections.Single(s => s.FileName == "groups.json");
        return JsonSerializer.Serialize(groups.Data, JsonOptions);
    }

    private async Task<T> WithDbAsync<T>(Func<FinMateDbContext, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<FinMateDbContext>());
    }

    private async Task<TestUser> NewUserAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!", "A Tester"));
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Password123!"));
        var token = (await login.Content.ReadFromJsonAsync<Wrapper<AuthData>>(JsonOptions))!.Data.AccessToken;
        var me = await ReadAsync<MeData>(HttpMethod.Get, "/api/v1/users/me", token);
        return new TestUser(me.Id, email, token);
    }

    private async Task<(TestUser Owner, Guid GroupId)> NewGroupAsync(string name = "Nhóm A")
    {
        var owner = await NewUserAsync();
        var group = await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/groups", owner.Token, new { name, type = "Friends" });
        return (owner, group.Id);
    }

    private async Task<TestUser> JoinAsync(TestUser owner, Guid groupId, string role = "Member")
    {
        var user = await NewUserAsync();
        var token = (await ReadAsync<InvitationData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/invitations", owner.Token, new { role })).Token;
        await ReadAsync<object>(HttpMethod.Post, "/api/v1/group-invitations/accept", user.Token, new { token });
        return user;
    }

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        return _client.SendAsync(request);
    }

    private async Task<T> ReadAsync<T>(HttpMethod method, string url, string token, object? body = null)
    {
        var response = await SendAsync(method, url, token, body);
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        return (await response.Content.ReadFromJsonAsync<Wrapper<T>>(JsonOptions))!.Data;
    }

    private sealed class SubjectCapturingEmailSender : IEmailSender
    {
        private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (string Subject, string Body)> _sent = new();

        public Task<bool> SendAsync(string toEmail, string subject, string body, CancellationToken ct = default)
        {
            _sent[toEmail.ToLowerInvariant()] = (subject, body);
            return Task.FromResult(true);
        }

        public (string Subject, string Body) For(string email) => _sent[email.ToLowerInvariant()];
    }
}
