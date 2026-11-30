using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Application.Auth;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review PR #48, G1: người lạ đăng ký bằng email của nạn nhân (chưa xác minh), nạn nhân sau đó đăng nhập Google.
/// Liên kết Google không được để mật khẩu chưa ai chứng minh sống tiếp trên tài khoản nạn nhân dùng.
/// </summary>
[Collection("Integration")]
public class GoogleLinkTakeoverTests : IClassFixture<AuthApiFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly AuthApiFactory _factory;
    private readonly CapturingEmailSender _email = new();

    public GoogleLinkTakeoverTests(AuthApiFactory factory)
    {
        _factory = factory;
    }

    private record AuthResultBody(bool Success, AuthResultData Data);
    private record AuthResultData(string AccessToken, string RefreshToken);

    private const string AttackerPassword = "AttackerPass123!";

    private HttpClient Client(bool requireEmailVerification)
        => _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(_email);
            services.RemoveAll<AuthOptions>();
            services.AddSingleton(new AuthOptions(requireEmailVerification));
        })).CreateClient();

    private static string NewEmail() => $"{Guid.NewGuid():N}@gmail.com";

    private static Task<HttpResponseMessage> GoogleLoginAsync(HttpClient client, string email, string sub)
        => client.PostAsJsonAsync("/api/v1/auth/google",
            new GoogleLoginRequest(FakeGoogleTokenVerifier.TokenFor(new GoogleUserInfo(sub, email, true, "Victim"))));

    private static Task<HttpResponseMessage> PasswordLoginAsync(HttpClient client, string email)
        => client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, AttackerPassword));

    [Fact]
    public async Task AnUnverifiedPasswordStopsWorkingOnceTheOwnerSignsInWithGoogle()
    {
        var client = Client(requireEmailVerification: true);
        var email = NewEmail();
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker")))
            .EnsureSuccessStatusCode();

        (await GoogleLoginAsync(client, email, $"sub-{Guid.NewGuid():N}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PasswordLoginAsync(client, email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized,
            "mật khẩu do người đăng ký đặt chưa từng được chứng minh là của chủ email");
    }

    [Fact]
    public async Task LinkingAnUnverifiedAccountRevokesItsSessionsAuditsAndTellsTheOwner()
    {
        var client = Client(requireEmailVerification: false);
        var email = NewEmail();
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker")))
            .EnsureSuccessStatusCode();
        var attacker = await (await PasswordLoginAsync(client, email)).Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);

        (await GoogleLoginAsync(client, email, $"sub-{Guid.NewGuid():N}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PasswordLoginAsync(client, email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(attacker!.Data.RefreshToken)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized, "phiên mở bằng mật khẩu chưa xác minh phải bị thu hồi");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Email == email);
        user.PasswordHash.Should().BeNull();
        user.EmailVerifiedAt.Should().NotBeNull();
        (await db.AuditLogs.AsNoTracking().AnyAsync(a => a.UserId == user.Id && a.EventType == AuditEvents.GoogleLinkedPasswordRemoved))
            .Should().BeTrue();

        var body = _email.BodyFor(email);
        body.Should().NotBeNull("chủ email phải được báo tài khoản vừa liên kết với Google");
        body.Should().Contain("Google");
        body.Should().NotMatchRegex(@"\d{6}", "email báo không kèm mã");
        body.Should().NotContain("http", "email báo không kèm link");
    }

    [Fact]
    public async Task AVerifiedAccountKeepsItsPasswordWhenLinked()
    {
        var client = Client(requireEmailVerification: false);
        var email = NewEmail();
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, AttackerPassword, "Owner")))
            .EnsureSuccessStatusCode();
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
            await db.Users.Where(u => u.Email == email)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailVerifiedAt, DateTimeOffset.UtcNow));
        }

        (await GoogleLoginAsync(client, email, $"sub-{Guid.NewGuid():N}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await PasswordLoginAsync(client, email)).StatusCode.Should().Be(HttpStatusCode.OK);
        _email.WasSentTo(email).Should().BeFalse();
    }
}
