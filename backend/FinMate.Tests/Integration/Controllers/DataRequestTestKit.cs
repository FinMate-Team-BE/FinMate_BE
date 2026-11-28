using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Phase 98: tài khoản nội bộ, gọi API bằng token bất kỳ và đọc DB cho test yêu cầu dữ liệu cá nhân.</summary>
internal sealed class DataRequestTestKit(AuthApiFactory factory, HttpClient client)
{
    public const string Queue = "/api/v1/ops/data-requests";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public sealed record Account(Guid Id, string Token, string Email);

    public async Task<Account> AccountAsync(UserRole role, Action<User>? customize = null)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var now = DateTimeOffset.UtcNow;
        var user = new User { Id = Guid.NewGuid(), Email = $"dsar{Guid.NewGuid():N}@finmate.local", DisplayName = "Người thử", Role = role, CreatedAt = now, UpdatedAt = now };
        customize?.Invoke(user);
        db.Users.Add(user);
        await db.SaveChangesAsync();
        return new Account(user.Id, scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(user), user.Email);
    }

    public async Task<Account> AdminAsync()
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var admin = await db.Users.AsNoTracking().SingleAsync(u => u.Email == AuthApiFactory.AdminEmail);
        return new Account(admin.Id, scope.ServiceProvider.GetRequiredService<ITokenService>().GenerateAccessToken(admin), admin.Email);
    }

    public async Task<T> InDbAsync<T>(Func<FinMateDbContext, Task<T>> action)
    {
        using var scope = factory.Services.CreateScope();
        return await action(scope.ServiceProvider.GetRequiredService<FinMateDbContext>());
    }

    public Task<HttpResponseMessage> SendAsync(HttpMethod method, string url, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: Json);
        }

        return client.SendAsync(request);
    }

    /// <summary>Gửi và đòi đúng mã; trả <c>data</c> (hoặc cả thân). Trả kèm chữ thô để quét dữ liệu cá nhân.</summary>
    public async Task<(JsonElement Data, string Raw)> ExpectAsync(HttpMethod method, string url, string token, object? body, HttpStatusCode expected)
    {
        var response = await SendAsync(method, url, token, body);
        var text = await response.Content.ReadAsStringAsync();
        response.StatusCode.Should().Be(expected, text);
        if (string.IsNullOrEmpty(text))
        {
            return (default, text);
        }

        var root = JsonDocument.Parse(text).RootElement.Clone();
        return (root.TryGetProperty("data", out var data) && data.ValueKind != JsonValueKind.Null ? data : root, text);
    }

    public async Task<string> ErrorCodeAsync(HttpMethod method, string url, string token, object? body, HttpStatusCode expected)
        => (await ExpectAsync(method, url, token, body, expected)).Data.GetProperty("error").GetProperty("code").GetString()!;

    public Task<DataSubjectRequest> LedgerForDeletionAsync(Guid deletionRequestId)
        => InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.DeletionRequestId == deletionRequestId));

    public Task<DataDeletionRequest> DeletionOfAsync(Guid userId)
        => InDbAsync(db => db.DataDeletionRequests.AsNoTracking().Where(d => d.UserId == userId).OrderByDescending(d => d.RequestedAt).FirstAsync());

    /// <summary>Ghi một phần cấu hình hệ thống qua API của Admin (gộp vào bản đang chạy).</summary>
    public async Task SaveConfigAsync(object content)
    {
        var admin = await AdminAsync();
        const string config = "/api/v1/admin/system-config";
        var version = (await ExpectAsync(HttpMethod.Get, config, admin.Token, null, HttpStatusCode.OK)).Data.GetProperty("version").GetInt32();
        await ExpectAsync(HttpMethod.Put, config, admin.Token, new { expectedVersion = version, content, note = "kiem thu" }, HttpStatusCode.OK);
    }
}
