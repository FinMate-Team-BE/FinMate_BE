using System.Net;
using FinMate.Application.Auth;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Phase 98 (D17, S4): khách thấy ngày xoá, tài khoản chỉ có Google xoá được bằng OTP, xem yêu cầu của mình, /app-config chỉ lộ mốc xoá.</summary>
[Collection("Integration")]
public class DataRequestCustomerTests : IClassFixture<DataExportApiFactory>
{
    private readonly DataExportApiFactory _factory;
    private readonly HttpClient _client;
    private readonly DataRequestTestKit _kit;

    public DataRequestCustomerTests(DataExportApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _kit = new DataRequestTestKit(factory, _client);
    }

    [Fact]
    public async Task DeletingTheAccount_Returns200WithTheDates_AndEmailsThem()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();

        var result = await api.ExpectAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = "Password123!" }, HttpStatusCode.OK);

        var deletion = await _kit.DeletionOfAsync(api.UserId);
        var row = await _kit.LedgerForDeletionAsync(deletion.Id);
        result.GetProperty("scheduledHardDeleteAt").GetDateTimeOffset().Should().Be(deletion.ScheduledHardDeleteAt);
        result.GetProperty("completeDueAt").GetDateTimeOffset().Should().Be(row.CompleteDueAt);
        var body = _factory.Email.BodyFor(api.Email);
        body.Should().Contain("đã nhận yêu cầu xoá tài khoản").And.NotContain("http", "không có link");
    }

    [Fact]
    public async Task AGoogleOnlyAccount_DeletesWithAnEmailCode()
    {
        var google = await _kit.AccountAsync(Domain.Enums.UserRole.User, u => { u.PasswordHash = null; u.GoogleId = $"sub-{Guid.NewGuid():N}"; u.EmailVerifiedAt = DateTimeOffset.UtcNow; });

        await _kit.ExpectAsync(HttpMethod.Post, "/api/v1/auth/account/deletion-otp", google.Token, null, HttpStatusCode.NoContent);
        var code = _factory.Email.CodeFor(google.Email);
        code.Should().NotBeNull();
        (await _kit.SendAsync(HttpMethod.Delete, "/api/v1/auth/account", google.Token, new { otp = "000000" })).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        await _kit.ExpectAsync(HttpMethod.Delete, "/api/v1/auth/account", google.Token, new { otp = code }, HttpStatusCode.OK);

        (await _kit.InDbAsync(db => db.DataSubjectRequests.CountAsync(r => r.UserId == google.Id))).Should().Be(1);
    }

    [Fact]
    public async Task AnAccountWithAPassword_DoesNotGetADeletionCode()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();

        (await api.ErrorCodeAsync(HttpMethod.Post, "/api/v1/auth/account/deletion-otp", null, HttpStatusCode.UnprocessableEntity))
            .Should().Be(AccountDeletionOtpService.NotNeeded);
    }

    [Fact]
    public async Task ACustomerSeesOnlyTheirOwnRequests()
    {
        var mine = await new LoanTestApi(_factory, _client).SignUpAsync();
        var other = await new LoanTestApi(_factory, _client).SignUpAsync();
        var exportId = await mine.RequestExportAsync(_factory);
        await other.RequestExportAsync(_factory);

        var list = await mine.ExpectAsync(HttpMethod.Get, "/api/v1/users/me/data-requests", null, HttpStatusCode.OK);

        var item = list.EnumerateArray().Should().ContainSingle().Subject;
        item.GetProperty("type").GetString().Should().Be("access");
        item.GetProperty("status").GetString().Should().Be("open");
        item.TryGetProperty("assignee", out _).Should().BeFalse();
        item.GetProperty("id").GetGuid().Should().Be(await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.ExportId == exportId).Select(r => r.Id).SingleAsync()));
    }

    [Fact]
    public async Task AppConfig_PublishesTheErasureDeadline_AndHidesTheDataRequestSettings()
    {
        await _kit.SaveConfigAsync(new
        {
            dataRequests = new
            {
                deadlines = new { erasure = new { days = 15, unit = "calendarDays" } },
                erasureSafetyDays = 2,
                holidays = new[] { new { name = "Ngày nghỉ bí mật", start = "2027-02-05", end = "2027-02-06" } },
            },
        });

        var response = await _client.GetAsync("/api/v1/app-config");
        var text = await response.Content.ReadAsStringAsync();

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        var data = System.Text.Json.JsonDocument.Parse(text).RootElement.GetProperty("data");
        data.GetProperty("accountDeletion").GetProperty("days").GetInt32().Should().Be(15);
        data.GetProperty("accountDeletion").GetProperty("unit").GetString().Should().Be("calendarDays");
        text.Should().NotContain("Ngày nghỉ bí mật");
    }
}
