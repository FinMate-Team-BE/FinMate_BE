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

    private HttpClient Client(bool requireEmailVerification, Func<string, Exception?>? auditFailure = null)
        => _factory.WithWebHostBuilder(builder => builder.ConfigureServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton<IEmailSender>(_email);
            services.RemoveAll<AuthOptions>();
            services.AddSingleton(new AuthOptions(requireEmailVerification));
            if (auditFailure is not null)
            {
                services.RemoveAll<IAuditLogService>();
                services.AddScoped<IAuditLogService>(sp => new FailingAudit(
                    new FinMate.Infrastructure.ExternalServices.AuditLogService(sp.GetRequiredService<FinMateDbContext>()), auditFailure));
            }
        })).CreateClient();

    /// <summary>Audit thật, nhưng ném lỗi do test chọn ở một sự kiện, để giả lập lỗi hoặc huỷ request giữa lúc liên kết.</summary>
    private sealed class FailingAudit(IAuditLogService inner, Func<string, Exception?> failure) : IAuditLogService
    {
        public Task LogAsync(string eventType, Guid? userId, string? ipAddress = null, object? metadata = null, CancellationToken ct = default)
            => failure(eventType) is { } error ? Task.FromException(error) : inner.LogAsync(eventType, userId, ipAddress, metadata, ct);
    }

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
    public async Task LinkingAnUnverifiedAccountKillsTheAttackersAccessTokenWhileTheOwnersNewOneWorks()
    {
        // Cùng một request vừa thu hồi phiên cũ vừa cấp phiên mới cho chủ email: phiên mới phải dùng được ngay (mốc thu hồi theo mili giây).
        var client = Client(requireEmailVerification: false);
        var email = NewEmail();
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker")))
            .EnsureSuccessStatusCode();
        var attacker = await (await PasswordLoginAsync(client, email)).Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);

        var linked = await GoogleLoginAsync(client, email, $"sub-{Guid.NewGuid():N}");
        var owner = (await linked.Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions))!.Data;

        (await MeAsync(client, attacker!.Data.AccessToken)).Should().Be(HttpStatusCode.Unauthorized, "access token của kẻ đăng ký trước");
        (await MeAsync(client, owner.AccessToken)).Should().Be(HttpStatusCode.OK, "phiên mới cấp trong cùng request với lệnh thu hồi");
    }

    [Fact]
    public async Task LinkingAVerifiedAccountRevokesNothing()
    {
        var client = Client(requireEmailVerification: false);
        var email = NewEmail();
        (await client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, AttackerPassword, "Owner")))
            .EnsureSuccessStatusCode();
        using (var scope = _factory.Services.CreateScope())
        {
            await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.Where(u => u.Email == email)
                .ExecuteUpdateAsync(s => s.SetProperty(u => u.EmailVerifiedAt, DateTimeOffset.UtcNow));
        }

        var session = await (await PasswordLoginAsync(client, email)).Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);
        (await GoogleLoginAsync(client, email, $"sub-{Guid.NewGuid():N}")).StatusCode.Should().Be(HttpStatusCode.OK);

        (await MeAsync(client, session!.Data.AccessToken)).Should().Be(HttpStatusCode.OK);
    }

    private static async Task<HttpStatusCode> MeAsync(HttpClient client, string token)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/users/me");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", token);
        return (await client.SendAsync(request)).StatusCode;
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

    // ------------------------------------------- review PR #50: liên kết phải nguyên tử

    public static TheoryData<string, string> MidwayFailures => new()
    {
        { "audit-link", AuditEvents.GoogleLinked },
        { "audit-removal", AuditEvents.GoogleLinkedPasswordRemoved },
        { "cancelled", AuditEvents.GoogleLinkedPasswordRemoved },
    };

    [Theory]
    [MemberData(nameof(MidwayFailures))]
    public async Task AFailureHalfwayThroughLinkingLeavesNoLinkAndTheRetryCleansUp(string kind, string failingEvent)
    {
        var email = NewEmail();
        var sub = $"sub-{Guid.NewGuid():N}";
        var plain = Client(requireEmailVerification: false);
        (await plain.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, AttackerPassword, "Attacker"))).EnsureSuccessStatusCode();
        var attacker = await (await PasswordLoginAsync(plain, email)).Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);

        // Lần một: hỏng giữa chừng (lỗi audit, hoặc request bị huỷ).
        var failing = Client(requireEmailVerification: false, auditFailure: e => e != failingEvent ? null
            : kind == "cancelled" ? new OperationCanceledException() : new InvalidOperationException("audit hong"));
        (await GoogleLoginAsync(failing, email, sub)).IsSuccessStatusCode.Should().BeFalse();

        using (var scope = _factory.Services.CreateScope())
        {
            var user = await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Users.AsNoTracking().SingleAsync(u => u.Email == email);
            user.GoogleId.Should().BeNull("hỏng giữa chừng thì chưa được có liên kết");
            user.PasswordHash.Should().NotBeNull();
            user.EmailVerifiedAt.Should().BeNull();
        }

        _email.WasSentTo(email).Should().BeFalse("email báo chỉ gửi sau khi liên kết đã lưu");

        // Lần hai: liên kết xong thật, và lần này phiên của kẻ đăng ký trước phải bị cắt.
        var retry = await (await GoogleLoginAsync(plain, email, sub)).Content.ReadFromJsonAsync<AuthResultBody>(JsonOptions);
        retry!.Success.Should().BeTrue();
        (await plain.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(attacker!.Data.RefreshToken)))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await PasswordLoginAsync(plain, email)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await plain.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshRequest(retry.Data.RefreshToken)))
            .StatusCode.Should().Be(HttpStatusCode.OK, "phiên mới của chủ email phát sau khi dọn xong nên không bị thu hồi");
    }
}
