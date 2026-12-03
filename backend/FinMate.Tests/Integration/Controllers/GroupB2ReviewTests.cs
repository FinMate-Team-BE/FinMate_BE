using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FinMate.API.Controllers;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Phase 105 (review PR #57, nhóm B2): duyệt không tạo hai lần khi lượt lưu đầu xung đột (#1), tất toán và nhắc nợ đồng thời không vượt nợ /
/// cooldown (#2, #4), <c>clientRequestId</c> của tất toán, ràng buộc DB (#10).
/// </summary>
[Collection("Integration")]
public class GroupB2ReviewTests : IClassFixture<AuthApiFactory>, IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();
    private readonly AuthApiFactory _factory;
    private readonly ConflictOnFirstSave _conflict = new();
    private readonly HttpClient _client;

    public GroupB2ReviewTests(AuthApiFactory factory)
    {
        _factory = factory;
        _client = factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<IEmailSender>();
            s.AddSingleton<IEmailSender>(new CapturingEmailSender());
            s.ConfigureDbContext<FinMateDbContext>(o => o.AddInterceptors(_conflict));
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
    private record InviteData(string? Token);
    private record ErrorBody(bool Success, ErrorData Error);
    private record ErrorData(string Code);
    private record TestUser(Guid Id, string Token);
    private record ApprovalData(Guid Id, string Status, Guid? ResultId);
    private record FundData(Guid Id, long BalanceCents);
    private record EntryResult(IdData Entry, FundData Fund);
    private record BalanceRow(Guid UserId, long NetCents);
    private record BalancesData(List<BalanceRow> Members);
    private record SettlementData(Guid Id, Guid FromUserId, Guid ToUserId, long AmountCents);

    // ---------- #1 Duyệt ----------

    [Fact]
    public async Task ApprovingABill_WhoseFirstSaveConflicts_CreatesOneBill_AndASecondApprovalIsRefused()
    {
        var (owner, b, _, groupId) = await NewGroupAsync(threshold: 5_000_000);
        await ReadAsync<IdData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/budgets", owner.Token, new { limitCents = 100_000_000L });
        await ReadAsync<object>(HttpMethod.Post, $"/api/v1/groups/{groupId}/bills", owner.Token, Bill("Mở kỳ ngân sách", 100_000, owner.Id, owner.Id, b.Id));
        var pending = await ReadAsync<ApprovalData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/bills", b.Token, Bill("Khách sạn", 6_000_000, b.Id, owner.Id, b.Id), HttpStatusCode.Accepted);

        _conflict.Arm<GroupBill>();
        await SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/approvals/{pending.Id}/approve", owner.Token);
        _conflict.Fired.Should().BeTrue("lượt lưu đầu phải xung đột thật trên kỳ ngân sách nhóm");

        await ExpectAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/approvals/{pending.Id}/approve", owner.Token, (HttpStatusCode)422, code: "GROUP_APPROVAL_NOT_PENDING");
        var (bills, approval) = await WithDbAsync(async db => (
            await db.GroupBills.CountAsync(x => x.GroupId == groupId && x.Title == "Khách sạn"),
            await db.GroupApprovals.AsNoTracking().SingleAsync(x => x.Id == pending.Id)));
        bills.Should().Be(1);
        approval.Status.Should().Be(GroupApprovalStatus.Approved);
        (await WithDbAsync(db => db.GroupBills.AnyAsync(x => x.Id == approval.ResultId))).Should().BeTrue("ResultId trỏ đúng hóa đơn đã tạo");
        (await BalancesAsync(groupId, owner)).Single(r => r.UserId == owner.Id).NetCents.Should().Be(-3_000_000 + 50_000);
    }

    [Fact]
    public async Task ApprovingAFundExpenseWithAWallet_WhoseFirstSaveConflicts_ChargesFundAndWalletOnce()
    {
        var (owner, b, _, groupId) = await NewGroupAsync(threshold: 5_000_000);
        var wallet = await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/financial-accounts", b.Token, new { accountType = "Cash", accountName = "Ví", initialBalanceCents = 20_000_000L });
        var fund = await ReadAsync<FundData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/funds", owner.Token, new { name = "Quỹ" });
        var category = await ReadAsync<IdData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/categories", owner.Token, new { name = "Ăn uống" });
        var entries = $"/api/v1/groups/{groupId}/funds/{fund.Id}/entries";
        await ReadAsync<EntryResult>(HttpMethod.Post, entries, owner.Token, new { kind = "Contribution", amountCents = 10_000_000L });
        var pending = await ReadAsync<ApprovalData>(HttpMethod.Post, entries, b.Token,
            new { kind = "Expense", amountCents = 6_000_000L, groupCategoryId = category.Id, financialAccountId = wallet.Id }, HttpStatusCode.Accepted);

        _conflict.Arm<GroupFundEntry>();
        await SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/approvals/{pending.Id}/approve", owner.Token);
        _conflict.Fired.Should().BeTrue("lượt lưu đầu phải xung đột thật trên số dư quỹ");

        await ExpectAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/approvals/{pending.Id}/approve", owner.Token, (HttpStatusCode)422, code: "GROUP_APPROVAL_NOT_PENDING");
        (await WithDbAsync(db => db.GroupFundEntries.CountAsync(e => e.FundId == fund.Id && e.Kind == GroupFundEntryKind.Expense))).Should().Be(1);
        (await WithDbAsync(db => db.GroupApprovals.AsNoTracking().SingleAsync(x => x.Id == pending.Id))).Status.Should().Be(GroupApprovalStatus.Approved);
        (await ReadAsync<FundData>(HttpMethod.Get, $"/api/v1/groups/{groupId}/funds/{fund.Id}", owner.Token)).BalanceCents.Should().Be(4_000_000);
        (await WithDbAsync(db => db.FinancialAccounts.AsNoTracking().SingleAsync(a => a.Id == wallet.Id))).BalanceCents.Should().Be(14_000_000, "ví người yêu cầu trừ đúng một lần");
    }

    /// <summary>
    /// Greptile PR #58 (P1): chờ duyệt với mã K → chủ tắt ngưỡng → gửi lại K (tạo thẳng) → duyệt. Duyệt phải trỏ ResultId vào đúng dòng đã có,
    /// không tạo thêm, quỹ và ví chỉ trừ một lần.
    /// </summary>
    [Fact]
    public async Task ApprovingARequestWhoseEntryWasAlreadyCreatedByAResend_PointsAtThatEntry_AndChargesOnce()
    {
        var (owner, b, _, groupId) = await NewGroupAsync(threshold: 5_000_000);
        var wallet = await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/financial-accounts", b.Token, new { accountType = "Cash", accountName = "Ví", initialBalanceCents = 20_000_000L });
        var fund = await ReadAsync<FundData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/funds", owner.Token, new { name = "Quỹ" });
        var category = await ReadAsync<IdData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/categories", owner.Token, new { name = "Ăn uống" });
        var entries = $"/api/v1/groups/{groupId}/funds/{fund.Id}/entries";
        await ReadAsync<EntryResult>(HttpMethod.Post, entries, owner.Token, new { kind = "Contribution", amountCents = 10_000_000L });
        var expense = new { kind = "Expense", amountCents = 6_000_000L, groupCategoryId = category.Id, financialAccountId = wallet.Id, clientRequestId = Guid.NewGuid() };
        var pending = await ReadAsync<ApprovalData>(HttpMethod.Post, entries, b.Token, expense, HttpStatusCode.Accepted);

        await ReadAsync<object>(HttpMethod.Put, $"/api/v1/groups/{groupId}/settings", owner.Token,
            new { debtSettlementMethod = "AiOptimized", requireApprovalAboveCents = (long?)null, weeklySummaryDay = 1 });
        var direct = await ReadAsync<EntryResult>(HttpMethod.Post, entries, b.Token, expense, HttpStatusCode.Created);

        var approved = await ReadAsync<ApprovalData>(HttpMethod.Post, $"/api/v1/groups/{groupId}/approvals/{pending.Id}/approve", owner.Token);

        approved.Status.Should().Be("Approved");
        approved.ResultId.Should().Be(direct.Entry.Id, "ResultId phải trỏ vào dòng thật");
        var stored = await WithDbAsync(db => db.GroupApprovals.AsNoTracking().SingleAsync(x => x.Id == pending.Id));
        stored.Status.Should().Be(GroupApprovalStatus.Approved);
        stored.ResultId.Should().Be(direct.Entry.Id);
        (await WithDbAsync(db => db.GroupFundEntries.CountAsync(e => e.FundId == fund.Id && e.Kind == GroupFundEntryKind.Expense))).Should().Be(1);
        (await ReadAsync<FundData>(HttpMethod.Get, $"/api/v1/groups/{groupId}/funds/{fund.Id}", owner.Token)).BalanceCents.Should().Be(4_000_000);
        (await WithDbAsync(db => db.FinancialAccounts.AsNoTracking().SingleAsync(a => a.Id == wallet.Id))).BalanceCents.Should().Be(14_000_000);
    }

    // ---------- #2 Tất toán ----------

    [Fact]
    public async Task TwoSettlementsOfTheWholeDebtAtOnce_OnlyOneIsRecorded()
    {
        var (owner, b, groupId) = await DebtAsync();   // owner nợ b 500.000

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/settlements", owner.Token, new { fromUserId = owner.Id, toUserId = b.Id, amountCents = 500_000L })));

        responses.Select(r => (int)r.StatusCode).Should().BeEquivalentTo([201, 422]);
        (await WithDbAsync(db => db.GroupSettlements.CountAsync(s => s.GroupId == groupId))).Should().Be(1);
        (await BalancesAsync(groupId, owner)).Should().OnlyContain(r => r.NetCents == 0);
    }

    [Fact]
    public async Task ASettlementResentWithTheSameClientRequestId_IsRecordedOnce()
    {
        var (owner, b, groupId) = await DebtAsync();
        var url = $"/api/v1/groups/{groupId}/settlements";
        var body = new { fromUserId = owner.Id, toUserId = b.Id, amountCents = 200_000L, clientRequestId = Guid.NewGuid() };

        var first = await ReadAsync<SettlementData>(HttpMethod.Post, url, owner.Token, body, HttpStatusCode.Created);
        (await ReadAsync<SettlementData>(HttpMethod.Post, url, owner.Token, body, HttpStatusCode.OK)).Id.Should().Be(first.Id);

        var parallel = new { fromUserId = owner.Id, toUserId = b.Id, amountCents = 100_000L, clientRequestId = Guid.NewGuid() };
        var responses = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => SendAsync(HttpMethod.Post, url, owner.Token, parallel)));
        responses.Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Created || r.StatusCode == HttpStatusCode.OK);

        (await WithDbAsync(db => db.GroupSettlements.CountAsync(s => s.GroupId == groupId))).Should().Be(2);
        (await BalancesAsync(groupId, owner)).Single(r => r.UserId == owner.Id).NetCents.Should().Be(-200_000);
    }

    [Fact]
    public async Task ReusingAClientRequestIdForADifferentSettlement_IsRefused()
    {
        var (owner, b, groupId) = await DebtAsync();
        var url = $"/api/v1/groups/{groupId}/settlements";
        var requestId = Guid.NewGuid();
        await ReadAsync<SettlementData>(HttpMethod.Post, url, owner.Token, new { fromUserId = owner.Id, toUserId = b.Id, amountCents = 200_000L, clientRequestId = requestId }, HttpStatusCode.Created);

        await ExpectAsync(HttpMethod.Post, url, owner.Token, (HttpStatusCode)422,
            new { fromUserId = owner.Id, toUserId = b.Id, amountCents = 300_000L, clientRequestId = requestId }, "GROUP_SETTLEMENT_REQUEST_REUSED");
        await ExpectAsync(HttpMethod.Post, url, b.Token, (HttpStatusCode)422,
            new { fromUserId = owner.Id, toUserId = owner.Id, amountCents = 200_000L, clientRequestId = requestId }, "GROUP_SETTLEMENT_INVALID");
        (await WithDbAsync(db => db.GroupSettlements.CountAsync(s => s.GroupId == groupId))).Should().Be(1);
    }

    // ---------- #4 Nhắc nợ ----------

    [Fact]
    public async Task TwoRemindersAtOnce_SendOnePush()
    {
        var (owner, b, groupId) = await DebtAsync();

        var responses = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ =>
            SendAsync(HttpMethod.Post, $"/api/v1/groups/{groupId}/members/{owner.Id}/remind-debt", b.Token)));

        responses.Select(r => (int)r.StatusCode).Should().BeEquivalentTo([200, 429]);
        (await WithDbAsync(db => db.GroupDebtReminders.CountAsync(r => r.GroupId == groupId))).Should().Be(1);
        (await WithDbAsync(db => db.ForecastAlerts.CountAsync(a => a.UserId == owner.Id && a.Kind == ForecastAlertKind.GroupDebtReminder))).Should().Be(1);
    }

    // ---------- #10 Ràng buộc DB ----------

    [Fact]
    public async Task TheDatabaseRefusesASelfSettlementAndADuplicateSplit()
    {
        var (owner, b, groupId) = await DebtAsync();
        var billId = await WithDbAsync(db => db.GroupBills.Where(x => x.GroupId == groupId).Select(x => x.Id).FirstAsync());

        var self = async () => await WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO group_settlements (id, group_id, from_user_id, to_user_id, amount_cents, created_at) VALUES ({Guid.NewGuid()}, {groupId}, {owner.Id}, {owner.Id}, 1, now())"));
        (await self.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("chk_group_settlements_parties");

        var split = async () => await WithDbAsync(db => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO group_bill_splits (id, bill_id, user_id, share_cents) VALUES ({Guid.NewGuid()}, {billId}, {b.Id}, 1)"));
        (await split.Should().ThrowAsync<PostgresException>()).Which.ConstraintName.Should().Be("uq_group_bill_splits_bill_user");
    }

    [Fact]
    public async Task TheMigrationGuard_StopsWhenViolatingRowsExist()
    {
        var (owner, _, groupId) = await DebtAsync();
        await WithDbAsync(async db =>
        {
            var script = db.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>()
                .GenerateScript("20261201152811_BankEventExpressionIndexes", "20261203163516_GroupB2ReviewFixes");
            var start = script.IndexOf("DO $$", StringComparison.Ordinal);
            var guard = script[start..(script.IndexOf("END $$;", start, StringComparison.Ordinal) + "END $$;".Length)];

            await using var tx = await db.Database.BeginTransactionAsync();
            await db.Database.ExecuteSqlRawAsync(guard);   // dữ liệu sạch: qua
            await db.Database.ExecuteSqlRawAsync("ALTER TABLE group_settlements DROP CONSTRAINT chk_group_settlements_parties");
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"INSERT INTO group_settlements (id, group_id, from_user_id, to_user_id, amount_cents, created_at) VALUES ({Guid.NewGuid()}, {groupId}, {owner.Id}, {owner.Id}, 1, now())");
            var run = async () => await db.Database.ExecuteSqlRawAsync(guard);
            (await run.Should().ThrowAsync<PostgresException>()).Which.MessageText.Should().Contain("1 self settlement(s)");
            await tx.RollbackAsync();
            return true;
        });
    }

    // ---------- helpers ----------

    /// <summary>b trả hóa đơn 1.000.000 chia đều với chủ nhóm: chủ nhóm nợ b 500.000.</summary>
    private async Task<(TestUser Owner, TestUser B, Guid GroupId)> DebtAsync()
    {
        var (owner, b, _, groupId) = await NewGroupAsync(threshold: null);
        await ReadAsync<object>(HttpMethod.Post, $"/api/v1/groups/{groupId}/bills", b.Token, Bill("Ăn tối", 1_000_000, b.Id, owner.Id, b.Id), HttpStatusCode.Created);
        return (owner, b, groupId);
    }

    private async Task<List<BalanceRow>> BalancesAsync(Guid groupId, TestUser viewer)
        => (await ReadAsync<BalancesData>(HttpMethod.Get, $"/api/v1/groups/{groupId}/balances", viewer.Token)).Members;

    private static object Bill(string title, long amount, Guid paidBy, params Guid[] split)
        => new { title, amountCents = amount, paidByUserId = paidBy, splitMode = "Equal", splits = split.Select(s => new { userId = s, shareCents = 0L }).ToArray() };

    private async Task<T> WithDbAsync<T>(Func<FinMateDbContext, Task<T>> work)
    {
        using var scope = _factory.Services.CreateScope();
        return await work(scope.ServiceProvider.GetRequiredService<FinMateDbContext>());
    }

    private async Task<TestUser> NewUserAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!", "B2 Tester"));
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Password123!"));
        var token = (await login.Content.ReadFromJsonAsync<Wrapper<AuthData>>(JsonOptions))!.Data.AccessToken;
        var me = await ReadAsync<MeData>(HttpMethod.Get, "/api/v1/users/me", token);
        return new TestUser(me.Id, token);
    }

    private async Task<(TestUser Owner, TestUser B, TestUser C, Guid GroupId)> NewGroupAsync(long? threshold)
    {
        var owner = await NewUserAsync();
        var group = await ReadAsync<IdData>(HttpMethod.Post, "/api/v1/groups", owner.Token, new { name = "B2", type = "Friends" });
        var b = await NewUserAsync();
        var c = await NewUserAsync();
        foreach (var u in new[] { b, c })
        {
            var invite = await ReadAsync<InviteData>(HttpMethod.Post, $"/api/v1/groups/{group.Id}/invitations", owner.Token, new { role = "Member" });
            await ReadAsync<object>(HttpMethod.Post, "/api/v1/group-invitations/accept", u.Token, new { token = invite.Token });
        }

        await ReadAsync<object>(HttpMethod.Put, $"/api/v1/groups/{group.Id}/settings", owner.Token, new
        {
            debtSettlementMethod = "AiOptimized",
            requireApprovalAboveCents = threshold,
            weeklySummaryDay = 1,
        });
        return (owner, b, c, group.Id);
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

    private async Task<T> ReadAsync<T>(HttpMethod method, string url, string token, object? body = null, HttpStatusCode? expect = null)
    {
        var response = await SendAsync(method, url, token, body);
        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        if (expect is { } status)
        {
            response.StatusCode.Should().Be(status);
        }

        return (await response.Content.ReadFromJsonAsync<Wrapper<T>>(JsonOptions))!.Data;
    }

    private async Task ExpectAsync(HttpMethod method, string url, string token, HttpStatusCode status, object? body = null, string? code = null)
    {
        var response = await SendAsync(method, url, token, body);
        response.StatusCode.Should().Be(status, await response.Content.ReadAsStringAsync());
        if (code is not null)
        {
            (await response.Content.ReadFromJsonAsync<ErrorBody>(JsonOptions))!.Error.Code.Should().Be(code);
        }
    }

    /// <summary>
    /// Ép một xung đột thật: ở lượt lưu đầu có thêm <typeparamref name="T"/>, đổi xmin của mọi kỳ ngân sách và quỹ đang bị sửa bằng một kết nối riêng
    /// ngay trước khi EF ghi. EF thấy xmin lệch và ném <see cref="DbUpdateConcurrencyException"/>, đúng như khi một request khác vừa ghi.
    /// </summary>
    private sealed class ConflictOnFirstSave : SaveChangesInterceptor
    {
        private Type? _armed;

        public bool Fired { get; private set; }

        public void Arm<T>()
        {
            _armed = typeof(T);
            Fired = false;
        }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            var context = eventData.Context!;
            if (_armed is { } type && context.ChangeTracker.Entries().Any(e => e.State == EntityState.Added && e.Entity.GetType() == type))
            {
                _armed = null;
                var periods = Modified<BudgetPeriod>(context, p => p.Id);
                var funds = Modified<GroupFund>(context, f => f.Id);
                await using var connection = new NpgsqlConnection(context.Database.GetConnectionString());
                await connection.OpenAsync(cancellationToken);
                await using var command = connection.CreateCommand();
                command.CommandText = "UPDATE budget_periods SET updated_at = updated_at WHERE id = ANY(@p); UPDATE group_funds SET updated_at = updated_at WHERE id = ANY(@f);";
                command.Parameters.AddWithValue("p", periods);
                command.Parameters.AddWithValue("f", funds);
                Fired = await command.ExecuteNonQueryAsync(cancellationToken) > 0;
            }

            return await base.SavingChangesAsync(eventData, result, cancellationToken);
        }

        private static Guid[] Modified<T>(DbContext context, Func<T, Guid> id) where T : class
            => context.ChangeTracker.Entries<T>().Where(e => e.State == EntityState.Modified).Select(e => id(e.Entity)).ToArray();
    }
}
