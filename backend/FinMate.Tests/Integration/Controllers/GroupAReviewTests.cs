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
    private record SummaryData(long TotalSpentCents, int ActiveGroupCount);
    private record ErrorBody(ErrorData Error);
    private record ErrorData(string Code);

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
    public async Task TwoOwnershipTransfersAtOnce_ExactlyOneOwnerRemains_AndTheLoserGets409Or403()
    {
        // Review độc lập PR #60 (P1-2): kiểm bất biến, không kiểm cặp mã cố định. Lượt thua nhận 409 nếu đã qua bước kiểm quyền trước khi
        // lượt kia commit (đọc lại sau khoá thấy mình không còn là chủ), hoặc 403 nếu tới sau; cả hai đều đúng.
        for (var round = 0; round < 5; round++)
        {
            var (owner, groupId) = await NewGroupAsync();
            var b = await JoinAsync(owner, groupId);
            var c = await JoinAsync(owner, groupId);

            var responses = await Task.WhenAll(
                SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/transfer-ownership", owner.Token, new { newOwnerUserId = b.Id }),
                SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/transfer-ownership", owner.Token, new { newOwnerUserId = c.Id }));

            responses.Count(r => r.StatusCode == HttpStatusCode.NoContent).Should().Be(1, $"vòng {round}");
            foreach (var loser in responses.Where(r => r.StatusCode != HttpStatusCode.NoContent))
            {
                ((int)loser.StatusCode).Should().BeOneOf([403, 409], $"vòng {round}");
                if (loser.StatusCode == HttpStatusCode.Conflict)
                {
                    (await ErrorCodeAsync(loser)).Should().Be("CONCURRENT_UPDATE");
                }
            }

            var owners = await WithDbAsync(db => db.GroupMembers.Where(m => m.GroupId == groupId && m.LeftAt == null && m.Role == GroupRole.Owner).Select(m => m.UserId).ToListAsync());
            owners.Should().ContainSingle();
            new[] { b.Id, c.Id }.Should().Contain(owners[0]);
        }
    }

    [Fact]
    public async Task ATransferThatHitsTheOneOwnerIndex_Gets409ConcurrentUpdate_NotA500()
    {
        // Review độc lập PR #60 (P1-2): ép đúng nhánh unique. Bản ghi A, B đã nạp; trong lúc đó một lượt khác đã đặt C làm chủ trong DB.
        var (owner, groupId) = await NewGroupAsync();
        var b = await JoinAsync(owner, groupId);
        var c = await JoinAsync(owner, groupId);

        using var scope = _factory.Services.CreateScope();
        var groups = scope.ServiceProvider.GetRequiredService<IGroupRepository>();
        var current = (await groups.GetActiveMemberAsync(groupId, owner.Id))!;
        var next = (await groups.GetActiveMemberAsync(groupId, b.Id))!;
        await WithDbAsync(async db =>
        {
            await db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == owner.Id).ExecuteUpdateAsync(x => x.SetProperty(m => m.Role, GroupRole.Manager));
            return await db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == c.Id).ExecuteUpdateAsync(x => x.SetProperty(m => m.Role, GroupRole.Owner));
        });

        var act = () => groups.TransferOwnershipAsync(current, next);

        var error = (await act.Should().ThrowAsync<FinMate.Application.Common.Exceptions.ConflictException>()).Which;
        error.ErrorCode.Should().Be("CONCURRENT_UPDATE");
        error.HttpStatusCode.Should().Be(409);
        (await ActiveOwnersAsync(groupId)).Should().Be(1);
    }

    // ---------- Review độc lập PR #60: các đường khác dưới khoá nhóm ----------

    [Fact]
    public async Task AnOldOwnerDeletingAfterTheTransferCommitted_Gets409_AndTheGroupStays()
    {
        // P2-5: lượt xoá đã qua bước kiểm "là chủ" rồi mới tới khoá; trong lúc chờ, quyền chủ đã sang B.
        var (owner, groupId) = await NewGroupAsync();
        var b = await JoinAsync(owner, groupId);

        var response = await WhileGroupLockedAsync(groupId,
            () => SendAsync(HttpMethod.Delete, $"/api/v1/groups/{groupId}", owner.Token),
            db => SwapOwnerAsync(db, groupId, owner.Id, b.Id));

        // Review lượt 2 (F1): request chắc chắn đang chờ khoá, tức đã qua bước kiểm "là chủ" trước khoá, nên chỉ 409 là đúng.
        response.StatusCode.Should().Be(HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync());
        (await ErrorCodeAsync(response)).Should().Be("CONCURRENT_UPDATE");
        (await WithDbAsync(db => db.Groups.IgnoreQueryFilters().Where(g => g.Id == groupId).Select(g => g.DeletedAt).SingleAsync())).Should().BeNull();
    }

    [Fact]
    public async Task AManagerWhoLosesRemoveMembersWhileWaiting_Gets409_AndNobodyIsRemoved()
    {
        // P2-3: người thao tác bị thu quyền giữa chừng.
        var (owner, groupId) = await NewGroupAsync();
        var manager = await JoinAsync(owner, groupId, "Manager");
        var target = await JoinAsync(owner, groupId);

        var response = await WhileGroupLockedAsync(groupId,
            () => SendAsync(HttpMethod.Delete, $"/api/v1/groups/{groupId}/members/{target.Id}", manager.Token),
            db => db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == manager.Id)
                .ExecuteUpdateAsync(x => x.SetProperty(m => m.PermissionsRevoked, GroupPermission.RemoveMembers)));

        response.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ErrorCodeAsync(response)).Should().Be("CONCURRENT_UPDATE");
        (await WithDbAsync(db => db.GroupMembers.AnyAsync(m => m.GroupId == groupId && m.UserId == target.Id && m.LeftAt == null))).Should().BeTrue();
    }

    [Fact]
    public async Task AnOpsTransferToSomeoneWhoLeftWhileWaiting_Fails_AndTheOwnerStays()
    {
        // P2-3: đường ops chuyển chủ chờ khoá nhóm và đọc lại người nhận sau khoá.
        var (owner, groupId) = await NewGroupAsync();
        var b = await JoinAsync(owner, groupId);

        var act = () => WhileGroupLockedAsync(groupId,
            () => InScopeAsync<FinMate.Application.Groups.IGroupSupportTransfer>(t => t.TransferAsync(Guid.NewGuid(), groupId, b.Id, null)),
            db => LeaveInDbAsync(db, groupId, b.Id));

        await act.Should().ThrowAsync<FinMate.Application.Common.Exceptions.NotFoundException>();
        var owners = await WithDbAsync(db => db.GroupMembers.Where(m => m.GroupId == groupId && m.LeftAt == null && m.Role == GroupRole.Owner).Select(m => m.UserId).ToListAsync());
        owners.Should().Equal(owner.Id);
    }

    [Fact]
    public async Task HandoverOnAccountDeletion_WaitsForTheLock_AndSkipsASuccessorWhoJustLeft()
    {
        // P2-3: bàn giao khi xoá tài khoản chọn người kế nhiệm sau khi khoá.
        var (owner, groupId) = await NewGroupAsync();
        var first = await JoinAsync(owner, groupId, "Manager");
        var second = await JoinAsync(owner, groupId);

        await WhileGroupLockedAsync(groupId,
            () => InScopeAsync<FinMate.Application.Groups.IGroupOwnershipHandover>(h => h.HandOverAsync(owner.Id)),
            db => LeaveInDbAsync(db, groupId, first.Id));

        var owners = await WithDbAsync(db => db.GroupMembers.Where(m => m.GroupId == groupId && m.LeftAt == null && m.Role == GroupRole.Owner).Select(m => m.UserId).ToListAsync());
        owners.Should().Equal(second.Id);
    }

    [Fact]
    public async Task HardDeletePromotesUnderTheLock_SkippingWhoeverLeftOrAwaitsDeletion()
    {
        // P2-1: người tạo nhóm chuyển chủ cho O rồi rời, nên xoá cứng O không khoá hàng groups qua SET NULL. P (Manager) đang chờ xoá,
        // Q (Manager) rời đúng lúc xoá cứng đang chờ khoá; người kế nhiệm phải là R.
        var (creator, groupId) = await NewGroupAsync();
        var o = await JoinAsync(creator, groupId);
        var p = await JoinAsync(creator, groupId, "Manager");
        var q = await JoinAsync(creator, groupId, "Manager");
        var r = await JoinAsync(creator, groupId);
        (await SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/transfer-ownership", creator.Token, new { newOwnerUserId = o.Id })).IsSuccessStatusCode.Should().BeTrue();
        (await SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/leave", creator.Token)).IsSuccessStatusCode.Should().BeTrue();
        await WithDbAsync(db => db.Users.Where(u => u.Id == p.Id).ExecuteUpdateAsync(x => x.SetProperty(u => u.DeletedAt, DateTimeOffset.UtcNow)));

        await WhileGroupLockedAsync(groupId,
            () => InScopeAsync<IUserHardDeleter>(d => d.HardDeleteAsync(o.Id)),
            db => LeaveInDbAsync(db, groupId, q.Id));

        var owners = await WithDbAsync(db => db.GroupMembers.Where(m => m.GroupId == groupId && m.LeftAt == null && m.Role == GroupRole.Owner).Select(m => m.UserId).ToListAsync());
        owners.Should().Equal(r.Id);
        (await WithDbAsync(db => db.GroupMembers.CountAsync(m => m.GroupId == groupId && m.Role == GroupRole.Owner))).Should().Be(1, "người vừa rời không được thành chủ");
    }

    [Fact]
    public async Task MySummaryStillLoads_WhenOneGroupLacksViewOverview()
    {
        // P1-1: cùng kịch bản G2 cho GET /groups/me/summary. Review lượt 2 (F2): mỗi nhóm có một khoản chi chung, nên tổng phải đúng bằng
        // phần của Y; nếu X bị cộng vào thì tổng lệch.
        var (owner, x) = await NewGroupAsync();
        var member = await JoinAsync(owner, x);
        await ReadAsync<object>(HttpMethod.Patch, $"/api/v1/groups/{x}/members/{member.Id}", owner.Token, new { revokedPermissions = new[] { "ViewOverview" } });
        var y = await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/groups", member.Token, new { name = "Y", type = "Friends" });
        await SpendSharedAsync(owner, x, 70_000);
        await SpendSharedAsync(member, y.Id, 30_000);

        var summary = await ReadAsync<SummaryData>(HttpMethod.Get, "/api/v1/groups/me/summary", member.Token);
        var ownerSummary = await ReadAsync<SummaryData>(HttpMethod.Get, "/api/v1/groups/me/summary", owner.Token);

        summary.ActiveGroupCount.Should().Be(2);
        summary.TotalSpentCents.Should().Be(30_000);
        ownerSummary.TotalSpentCents.Should().Be(70_000, "khoản chi ở X đã thật sự vào số liệu của nhóm");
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

    /// <summary>
    /// Giữ khoá hàng <c>groups</c> trong một transaction riêng, khởi động <paramref name="start"/>, chờ tới khi Postgres thấy nó đang đợi
    /// chính khoá này, đổi DB bằng <paramref name="change"/> như một thao tác đồng thời vừa commit, rồi nhả khoá và chờ kết quả.
    /// Review lượt 2 PR #60 (F1): không chờ một khoảng cố định, vì một request chậm có thể chưa tới bước kiểm quyền trước khoá; khi đó
    /// nó đọc trạng thái sau thay đổi và test không còn kiểm nhánh "đọc lại sau khoá".
    /// </summary>
    private async Task<T> WhileGroupLockedAsync<T>(Guid groupId, Func<Task<T>> start, Func<FinMateDbContext, Task> change)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync();
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT id FROM groups WHERE id = {groupId} FOR NO KEY UPDATE");
        var holder = await db.Database.SqlQuery<int>($"SELECT pg_backend_pid() AS \"Value\"").SingleAsync();

        var operation = Task.Run(start);
        await WaitUntilBlockedByAsync(holder, operation);

        await change(db);
        await transaction.CommitAsync();
        return await operation;
    }

    /// <summary>
    /// Thăm dò <c>pg_stat_activity</c> từ một kết nối khác (không trong transaction, vì trong transaction Postgres giữ nguyên ảnh chụp
    /// của view này) tới khi có tiến trình đang chờ khoá do <paramref name="holderPid"/> giữ. Tổng thời gian chờ tối đa 10 giây.
    /// </summary>
    private async Task WaitUntilBlockedByAsync(int holderPid, Task operation)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (true)
        {
            if (operation.IsCompleted)
            {
                await operation;
                throw new Xunit.Sdk.XunitException("Thao tác đã xong mà không chờ khoá nhóm.");
            }

            var waiting = await WithDbAsync(db => db.Database.SqlQuery<int>(
                    $"SELECT count(*)::int AS \"Value\" FROM pg_stat_activity WHERE wait_event_type = 'Lock' AND {holderPid} = ANY(pg_blocking_pids(pid))")
                .SingleAsync());
            if (waiting > 0)
            {
                return;
            }

            if (DateTime.UtcNow > deadline)
            {
                throw new Xunit.Sdk.XunitException("Sau 10 giây vẫn không thấy thao tác nào chờ khoá nhóm.");
            }

            await Task.Delay(TimeSpan.FromMilliseconds(25));
        }
    }

    private Task WhileGroupLockedAsync(Guid groupId, Func<Task> start, Func<FinMateDbContext, Task> change)
        => WhileGroupLockedAsync(groupId, async () => { await start(); return true; }, change);

    private async Task InScopeAsync<TService>(Func<TService, Task> work) where TService : notnull
    {
        using var scope = _factory.Services.CreateScope();
        await work(scope.ServiceProvider.GetRequiredService<TService>());
    }

    private static Task LeaveInDbAsync(FinMateDbContext db, Guid groupId, Guid userId)
        => db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == userId).ExecuteUpdateAsync(x => x.SetProperty(m => m.LeftAt, DateTimeOffset.UtcNow));

    private static async Task SwapOwnerAsync(FinMateDbContext db, Guid groupId, Guid from, Guid to)
    {
        await db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == from).ExecuteUpdateAsync(x => x.SetProperty(m => m.Role, GroupRole.Manager));
        await db.GroupMembers.Where(m => m.GroupId == groupId && m.UserId == to).ExecuteUpdateAsync(x => x.SetProperty(m => m.Role, GroupRole.Owner));
    }

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response)
        => (await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code;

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

    /// <summary>Một khoản chi tiền mặt chia sẻ vào nhóm, từ một ví mới của người đó.</summary>
    private async Task SpendSharedAsync(TestUser user, Guid groupId, long amount)
    {
        var account = await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/financial-accounts", user.Token, new { accountType = "Cash", accountName = "Ví", initialBalanceCents = 50_000_000L });
        await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/transactions", user.Token, new
        {
            financialAccountId = account.Id,
            amountCents = amount,
            transactionType = "Debit",
            transactedAt = DateTimeOffset.UtcNow,
            groupId,
        });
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
