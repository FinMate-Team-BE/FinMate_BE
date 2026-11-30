using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Tài sản ròng qua HTTP trên Postgres thật: đúng số (BR-19, 20, 21) và không ai thấy dữ liệu của người khác.</summary>
[Collection("Integration")]
public class NetWorthControllerTests : IClassFixture<AuthApiFactory>
{
    private const string Url = "/api/v1/me/net-worth";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly DateOnly NextDue = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(10);

    private readonly HttpClient _client;
    private readonly AuthApiFactory _factory;

    public NetWorthControllerTests(AuthApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<(string Token, Guid UserId)> NewUserAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!", "Worth User"));
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Password123!"));
        var body = await login.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        return (body.GetProperty("data").GetProperty("accessToken").GetString()!, userId);
    }

    private async Task<(HttpStatusCode Status, JsonElement Data)> GetAsync(string? token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, Url);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var response = await _client.SendAsync(request);
        return response.IsSuccessStatusCode
            ? (response.StatusCode, (await response.Content.ReadFromJsonAsync<JsonElement>(JsonOptions)).GetProperty("data"))
            : (response.StatusCode, default);
    }

    private async Task AddAsync(params object[] rows)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        db.AddRange(rows);
        await db.SaveChangesAsync();
    }

    private static FinancialAccount Wallet(Guid userId, string name, long balance, bool inForecast = true, bool deleted = false)
    {
        var now = DateTimeOffset.UtcNow;
        return new FinancialAccount
        {
            Id = Guid.NewGuid(), UserId = userId, AccountName = name, AccountType = AccountType.Cash, BalanceCents = balance,
            IncludeInForecast = inForecast, CreatedAt = now, UpdatedAt = now, DeletedAt = deleted ? now : null,
        };
    }

    private static Loan Loan(
        Guid userId, string title, LoanDirection direction, long principal, long repaid = 0, DateOnly? due = null,
        LoanStatus status = LoanStatus.Open, bool deleted = false)
    {
        var now = DateTimeOffset.UtcNow;
        return new Loan
        {
            Id = Guid.NewGuid(), UserId = userId, Title = title, Counterparty = "Bạn", Direction = direction, PrincipalCents = principal,
            RepaidCents = repaid, StartDate = new DateOnly(2026, 1, 1), DueDate = due, Status = status, CreatedAt = now, UpdatedAt = now,
            SettledAt = status == LoanStatus.Settled ? now : null, DeletedAt = deleted ? now : null,
        };
    }

    private static RecurringItem Installment(Guid userId, string name, long amount, int total, int prepaid, bool deleted = false)
    {
        var now = DateTimeOffset.UtcNow;
        return new RecurringItem
        {
            Id = Guid.NewGuid(), UserId = userId, Direction = RecurringDirection.Outflow, Name = name, AmountCents = amount,
            Cadence = RecurringCadence.Monthly, NextDueDate = NextDue, AnchorDay = NextDue.Day, TotalOccurrences = total,
            PrepaidOccurrences = prepaid, Status = RecurringStatus.Active, CreatedAt = now, UpdatedAt = now,
            DeletedAt = deleted ? now : null,
        };
    }

    private static long Money(JsonElement data, string name) => data.GetProperty(name).GetInt64();

    private static string[] Names(JsonElement data, string list, string field)
        => data.GetProperty(list).EnumerateArray().Select(e => e.GetProperty(field).GetString()!).ToArray();

    [Fact]
    public async Task TheNumbersAddUp_ADuplicateDebtIsCountedOnce_AndNobodySeesSomeoneElsesData()
    {
        var (mine, me) = await NewUserAsync();
        var (theirs, them) = await NewUserAsync();
        await AddAsync(
            Wallet(me, "Ví chính", 10_000_000),
            Wallet(me, "Sổ tiết kiệm", 50_000_000, inForecast: false),
            Wallet(me, "Thấu chi", -2_000_000),
            Wallet(me, "Ví đã xoá", 999_000_000, deleted: true),
            Loan(me, "Cho bạn mượn", LoanDirection.Lend, 5_000_000, repaid: 1_000_000),
            Loan(me, "Vay chị", LoanDirection.Borrow, 3_000_000),
            Loan(me, "Vay mua máy", LoanDirection.Borrow, 8_000_000),
            Loan(me, "Đã trả xong", LoanDirection.Borrow, 700_000, repaid: 700_000, status: LoanStatus.Settled),
            Loan(me, "Khoản đã xoá", LoanDirection.Borrow, 600_000, deleted: true),
            Installment(me, "Trả góp máy", 2_000_000, total: 6, prepaid: 2),
            Installment(me, "Trả góp đã xoá", 1_000_000, total: 6, prepaid: 0, deleted: true),
            Wallet(them, "Ví người khác", 123_000),
            Loan(them, "Nợ người khác", LoanDirection.Borrow, 456_000));

        var (myStatus, data) = await GetAsync(mine);
        var (theirStatus, other) = await GetAsync(theirs);
        var (anonymous, _) = await GetAsync(null);

        (myStatus, theirStatus).Should().Be((HttpStatusCode.OK, HttpStatusCode.OK));

        (Money(data, "walletsCents"), Money(data, "receivablesCents"), Money(data, "totalAssetsCents"))
            .Should().Be((58_000_000L, 4_000_000L, 62_000_000L));
        (Money(data, "loanDebtCents"), Money(data, "installmentDebtCents"), Money(data, "totalLiabilitiesCents"))
            .Should().Be((3_000_000L, 8_000_000L, 11_000_000L));
        Money(data, "netWorthCents").Should().Be(51_000_000);
        // Người mới đăng ký có thể có sẵn ví mặc định (số dư 0) nên chỉ xét các ví vừa thêm.
        Names(data, "wallets", "name").Should().Contain(["Ví chính", "Sổ tiết kiệm", "Thấu chi"])
            .And.NotContain(["Ví đã xoá", "Ví người khác"]);
        Names(data, "receivables", "title").Should().Equal("Cho bạn mượn");
        Names(data, "loanDebts", "title").Should().BeEquivalentTo("Vay chị", "Vay mua máy");
        data.GetProperty("loanDebts").EnumerateArray().Single(l => !l.GetProperty("counted").GetBoolean())
            .GetProperty("title").GetString().Should().Be("Vay mua máy");
        data.GetProperty("installmentDebts").EnumerateArray().Should().ContainSingle()
            .Which.GetProperty("remainingPeriods").GetInt32().Should().Be(4);
        data.GetProperty("warnings").EnumerateArray().Select(w => w.GetString()).Should().Equal("possible_duplicate_debt");

        (Money(other, "totalAssetsCents"), Money(other, "totalLiabilitiesCents"), Money(other, "netWorthCents"))
            .Should().Be((123_000L, 456_000L, -333_000L));
        Names(other, "wallets", "name").Should().Contain("Ví người khác").And.NotContain("Ví chính");
        Names(other, "loanDebts", "title").Should().Equal("Nợ người khác");
        other.GetProperty("installmentDebts").GetArrayLength().Should().Be(0);
        anonymous.Should().Be(HttpStatusCode.Unauthorized);
    }
}
