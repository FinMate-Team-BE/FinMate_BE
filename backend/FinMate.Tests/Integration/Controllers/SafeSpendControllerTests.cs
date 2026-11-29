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

/// <summary>Chi an toàn qua HTTP trên Postgres thật: khai các nhóm chi → hai API trả cùng một trạng thái (BR-SAFE-02, 09, 10).</summary>
[Collection("Integration")]
public class SafeSpendControllerTests : IClassFixture<AuthApiFactory>
{
    private const string Declarations = "/api/v1/me/cost-declarations";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string[] AllGroups = ["debt", "fixed", "irregular", "saving"];

    private readonly HttpClient _client;
    private readonly AuthApiFactory _factory;

    public SafeSpendControllerTests(AuthApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    private async Task<(string Token, string Email)> NewUserAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, "Password123!", "Safe User"));
        var login = await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, "Password123!"));
        var body = await login.Content.ReadFromJsonAsync<JsonElement>(JsonOptions);
        return (body.GetProperty("data").GetProperty("accessToken").GetString()!, email);
    }

    private async Task<(HttpStatusCode Status, JsonElement Body)> SendAsync(string? token, HttpMethod method, string url, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: JsonOptions);
        }

        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var response = await _client.SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonSerializer.Deserialize<JsonElement>(text, JsonOptions));
    }

    private async Task<JsonElement> DataAsync(string token, HttpMethod method, string url, object? body = null)
    {
        var (status, response) = await SendAsync(token, method, url, body);
        status.Should().Be(HttpStatusCode.OK, response.ValueKind == JsonValueKind.Undefined ? "" : response.ToString());
        return response.GetProperty("data");
    }

    private async Task SetIncomeAsync(string email, long income)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        await db.Users.Where(u => u.Email == email).ExecuteUpdateAsync(s => s.SetProperty(u => u.MonthlyIncomeCents, income));
    }

    private async Task AddMonthlyBillAsync(string email, long amount)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();
        var now = DateTimeOffset.UtcNow;
        db.RecurringItems.Add(new RecurringItem
        {
            Id = Guid.NewGuid(), UserId = userId, Direction = RecurringDirection.Outflow, Name = "Tiền nhà", AmountCents = amount,
            Cadence = RecurringCadence.Monthly, NextDueDate = DateOnly.FromDateTime(now.UtcDateTime).AddDays(3), AnchorDay = 5,
            Status = RecurringStatus.Active, CreatedAt = now, UpdatedAt = now,
        });
        await db.SaveChangesAsync();
    }

    [Fact]
    public async Task ANewUserHasNothingConfirmed_AndGetsNoSafeNumberAnywhere()
    {
        var (token, email) = await NewUserAsync();
        await SetIncomeAsync(email, 17_000_000);

        var declarations = await DataAsync(token, HttpMethod.Get, Declarations);
        var mine = await DataAsync(token, HttpMethod.Get, "/api/v1/me/spendable");
        var forecast = await DataAsync(token, HttpMethod.Get, "/api/v1/forecast/spendable");

        declarations.GetProperty("groups").EnumerateObject().Select(g => g.Value.GetString()).Should().AllBe("unknown").And.HaveCount(4);
        mine.GetProperty("safeTodayBasis").GetString().Should().Be("incomplete");
        mine.GetProperty("safeTodayCents").ValueKind.Should().Be(JsonValueKind.Null);
        mine.GetProperty("safeSpend").GetProperty("missingGroups").GetArrayLength().Should().Be(4);
        (forecast.GetProperty("perDayBasis").GetString(), forecast.GetProperty("perDayCents").GetInt64()).Should().Be(("incomplete", 0L));
    }

    [Fact]
    public async Task ConfirmingEveryGroupGivesANumber_AndACostAddedLaterIsTakenOut()
    {
        var (token, email) = await NewUserAsync();
        await SetIncomeAsync(email, 17_000_000);

        var confirmed = await DataAsync(token, HttpMethod.Put, Declarations, new SetCostDeclarationsRequest(AllGroups, 3_000_000));
        var before = (await DataAsync(token, HttpMethod.Get, "/api/v1/me/spendable")).GetProperty("safeSpend");
        await AddMonthlyBillAsync(email, 5_000_000);
        var after = (await DataAsync(token, HttpMethod.Get, "/api/v1/me/spendable")).GetProperty("safeSpend");

        confirmed.GetProperty("groups").GetProperty("fixed").GetString().Should().Be("none");
        confirmed.GetProperty("savingAmountCents").GetInt64().Should().Be(3_000_000);
        (before.GetProperty("status").GetString(), before.GetProperty("freeCents").GetInt64()).Should().Be(("plan", 14_000_000L));
        (after.GetProperty("groups").GetProperty("fixed").GetString(), after.GetProperty("freeCents").GetInt64())
            .Should().Be(("declared", 9_000_000L));
    }

    [Fact]
    public async Task DeclarationsBelongToTheirOwner_AndBadInputIsRefused()
    {
        var (first, _) = await NewUserAsync();
        var (second, _) = await NewUserAsync();
        await DataAsync(first, HttpMethod.Put, Declarations, new SetCostDeclarationsRequest(AllGroups, null));

        var other = await DataAsync(second, HttpMethod.Get, Declarations);
        var (unknownGroup, _) = await SendAsync(second, HttpMethod.Put, Declarations, new SetCostDeclarationsRequest(["rent"], null));
        var (negative, _) = await SendAsync(second, HttpMethod.Put, Declarations, new SetCostDeclarationsRequest(["debt"], -1));
        var (anonymous, _) = await SendAsync(null, HttpMethod.Get, Declarations);

        other.GetProperty("groups").GetProperty("debt").GetString().Should().Be("unknown");
        (unknownGroup, negative, anonymous).Should().Be((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest, HttpStatusCode.Unauthorized));
    }
}
