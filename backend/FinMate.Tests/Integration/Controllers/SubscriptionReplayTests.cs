using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Subscriptions;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review SePay G1/G4 (PR #46): một <c>clientRequestId</c> đã có giao dịch không được mở khoá việc mới. Gửi lại chỉ được miễn lượt, không miễn cổng gói;
/// chat / voice trả lại giao dịch cũ mà không gọi AI hay STT; id của người khác coi như chưa có.
/// </summary>
[Collection("Integration")]
public class SubscriptionReplayTests : IClassFixture<SubscriptionApiFactory>, IAsyncLifetime
{
    private const string Password = "Password123!";
    private static readonly Guid FreePlanId = Guid.Parse("5a1f0c52-6f0e-4f0b-9a55-0a6c1d7e0001");
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SubscriptionApiFactory _factory;
    private readonly HttpClient _client;

    public SubscriptionReplayTests(SubscriptionApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public async Task InitializeAsync() => await _factory.SetFeaturesAsync(subscriptions: true);

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record Account(Guid Id, string Token, Guid WalletId);

    private static HttpRequestMessage Request(HttpMethod method, string url, string token, object? payload = null)
    {
        var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (payload is not null)
        {
            request.Content = JsonContent.Create(payload, options: Json);
        }

        return request;
    }

    private static async Task<JsonElement> DataAsync(HttpResponseMessage response)
    {
        var body = await response.Content.ReadAsStringAsync();
        response.IsSuccessStatusCode.Should().BeTrue(body);
        return JsonDocument.Parse(body).RootElement.GetProperty("data");
    }

    private static async Task<string> ErrorCodeAsync(HttpResponseMessage response)
        => JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("error").GetProperty("code").GetString()!;

    private async Task<Account> AccountAsync()
    {
        var email = $"{Guid.NewGuid():N}@finmate.local";
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Replay Test"));
        var login = await DataAsync(await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password)));
        var token = login.GetProperty("accessToken").GetString()!;
        var id = (await DataAsync(await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/users/me", token)))).GetProperty("id").GetGuid();
        var wallet = await DataAsync(await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/financial-accounts", token, new { accountName = "Tien mat", accountType = "Cash", initialBalanceCents = 1_000_000 })));
        return new Account(id, token, wallet.GetProperty("id").GetGuid());
    }

    private async Task<Guid> ManualTransactionAsync(Account user, Guid clientRequestId)
        => (await DataAsync(await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/transactions", user.Token, new
        {
            financialAccountId = user.WalletId,
            amountCents = 30_000,
            transactionType = "Debit",
            transactedAt = DateTimeOffset.UtcNow,
            clientRequestId,
        })))).GetProperty("id").GetGuid();

    private static string AutoSaveText(string tag)
    {
        var text = $"replay-test {tag} {Guid.NewGuid():N}";
        FakeAIServiceClient.SetChat(text, new ChatParseResponse("add_expense", null, new ChatParseEntry("expense", 45_000, text, null, "food", null, true, false), null, 5));
        return text;
    }

    private Task<HttpResponseMessage> ChatAsync(Account user, string text, Guid? clientRequestId, HttpClient? client = null)
        => (client ?? _client).SendAsync(Request(HttpMethod.Post, "/api/v1/transactions/chat", user.Token, new { text, clientRequestId }));

    private Task<HttpResponseMessage> VoiceAsync(Account user, Guid? clientRequestId, HttpClient? client = null)
    {
        var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent([0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x41, 0x56, 0x45]);
        audio.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(audio, "file", "a.wav");
        if (clientRequestId is { } id)
        {
            form.Add(new StringContent(id.ToString()), "clientRequestId");
        }

        var request = Request(HttpMethod.Post, "/api/v1/transactions/voice", user.Token);
        request.Content = form;
        return (client ?? _client).SendAsync(request);
    }

    private async Task<int> UsedAsync(Guid userId, string feature)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().SubscriptionUsages.AsNoTracking()
            .Where(u => u.UserId == userId && u.FeatureKey == feature).SumAsync(u => u.Used);
    }

    /// <summary>Tắt một chức năng của gói miễn phí trong lúc chạy <paramref name="body"/> (bộ test dùng chung DB, nên luôn trả lại).</summary>
    private async Task WithFreePlanFeatureOffAsync(string feature, Func<Task> body)
    {
        async Task SetAsync(bool enabled)
        {
            using var scope = _factory.Services.CreateScope();
            await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().SubscriptionPlanFeatures
                .Where(f => f.PlanId == FreePlanId && f.FeatureKey == feature)
                .ExecuteUpdateAsync(s => s.SetProperty(f => f.Enabled, enabled));
        }

        await SetAsync(false);
        try
        {
            await body();
        }
        finally
        {
            await SetAsync(true);
        }
    }

    [Fact]
    public async Task Chat_AFreeUserWithoutTheFeature_ReplayingAnOldIdWithNewText_IsLocked_AndTheAiIsNotCalled()
    {
        var user = await AccountAsync();
        var oldId = Guid.NewGuid();
        await ManualTransactionAsync(user, oldId);

        await WithFreePlanFeatureOffAsync(SubscriptionFeatures.AiChat, async () =>
        {
            var response = await ChatAsync(user, "tháng này tôi tiêu bao nhiêu", oldId);

            response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await ErrorCodeAsync(response)).Should().Be(SubscriptionErrorCodes.FeatureLocked);
        });

        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(0);
    }

    [Fact]
    public async Task Voice_AFreeUserWithoutTheFeature_ReplayingAnOldId_IsLocked_AndNeitherSttNorAiIsCalled()
    {
        var user = await AccountAsync();
        var oldId = Guid.NewGuid();
        await ManualTransactionAsync(user, oldId);
        _factory.Stt.Hear(user.Id, "tháng này tôi tiêu bao nhiêu");

        await WithFreePlanFeatureOffAsync(SubscriptionFeatures.VoiceInput, async () =>
        {
            var response = await VoiceAsync(user, oldId);

            response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await ErrorCodeAsync(response)).Should().Be(SubscriptionErrorCodes.FeatureLocked);
        });

        _factory.Stt.CallsFor(user.Id).Should().Be(0);
        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(0);
    }

    [Fact]
    public async Task Chat_ReplayingTheSameSavedRequest_ReturnsTheSavedTransaction_WithoutTheAiOrATurn()
    {
        var user = await AccountAsync();
        var text = AutoSaveText("chat-replay");
        var id = Guid.NewGuid();
        var first = await DataAsync(await ChatAsync(user, text, id));
        first.GetProperty("action").GetString().Should().Be(ChatActions.Saved);
        var savedId = first.GetProperty("transaction").GetProperty("id").GetGuid();

        var again = await DataAsync(await ChatAsync(user, text, id));

        again.GetProperty("action").GetString().Should().Be(ChatActions.Saved);
        again.GetProperty("transaction").GetProperty("id").GetGuid().Should().Be(savedId);
        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(1);
        (await UsedAsync(user.Id, SubscriptionFeatures.AiChat)).Should().Be(1);
    }

    [Fact]
    public async Task Voice_ReplayingTheSameSavedRequest_ReturnsTheSavedTransaction_WithoutSttAiOrATurn()
    {
        var user = await AccountAsync();
        var text = AutoSaveText("voice-replay");
        _factory.Stt.Hear(user.Id, text);
        var id = Guid.NewGuid();
        var first = await DataAsync(await VoiceAsync(user, id));
        var savedId = first.GetProperty("chat").GetProperty("transaction").GetProperty("id").GetGuid();

        var again = await DataAsync(await VoiceAsync(user, id));

        again.GetProperty("chat").GetProperty("transaction").GetProperty("id").GetGuid().Should().Be(savedId);
        _factory.Stt.CallsFor(user.Id).Should().Be(1);
        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(1);
        (await UsedAsync(user.Id, SubscriptionFeatures.VoiceInput)).Should().Be(1);
    }

    [Fact]
    public async Task Chat_ParallelRequestsWithTheSameId_CallTheAiOnce_AndSaveOneTransaction()
    {
        var user = await AccountAsync();
        var text = AutoSaveText("chat-parallel");
        FakeAIServiceClient.SetChatDelay(text, TimeSpan.FromMilliseconds(400));
        var id = Guid.NewGuid();

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => ChatAsync(user, text, id)));

        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(1);
        responses.Should().Contain(r => r.IsSuccessStatusCode);
        responses.Where(r => !r.IsSuccessStatusCode).Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Conflict);
        await AssertOneTransactionAsync(user.Id, id);
    }

    [Fact]
    public async Task Voice_ParallelRequestsWithTheSameId_CallSttOnce()
    {
        var user = await AccountAsync();
        var text = AutoSaveText("voice-parallel");
        _factory.Stt.Hear(user.Id, text);
        _factory.Stt.Delay = TimeSpan.FromMilliseconds(400);
        var id = Guid.NewGuid();
        try
        {
            var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => VoiceAsync(user, id)));

            _factory.Stt.CallsFor(user.Id).Should().Be(1);
            FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(1);
            responses.Where(r => !r.IsSuccessStatusCode).Should().OnlyContain(r => r.StatusCode == HttpStatusCode.Conflict);
            await AssertOneTransactionAsync(user.Id, id);
        }
        finally
        {
            _factory.Stt.Delay = TimeSpan.Zero;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnotherUsersId_IsNeverSeen(bool voice)
    {
        var owner = await AccountAsync();
        var other = await AccountAsync();
        var id = Guid.NewGuid();
        var ownersTransaction = await ManualTransactionAsync(owner, id);
        var text = AutoSaveText("foreign-id");
        _factory.Stt.Hear(other.Id, text);

        var data = await DataAsync(voice ? await VoiceAsync(other, id) : await ChatAsync(other, text, id));

        var chat = voice ? data.GetProperty("chat") : data;
        var transaction = chat.GetProperty("transaction");
        transaction.GetProperty("id").GetGuid().Should().NotBe(ownersTransaction);
        transaction.GetProperty("amountCents").GetInt64().Should().Be(45_000, "người kia nhận giao dịch của chính mình, không phải giao dịch 30.000 của chủ id");
        FakeAIServiceClient.ChatCallsFor(other.Id).Should().Be(1);
        await AssertOneTransactionAsync(owner.Id, id);
        await AssertOneTransactionAsync(other.Id, id);
    }

    [Fact]
    public async Task Parse_HasNoReplayPath_AnOldIdInTheBodyIsIgnored_AndTheGateStillApplies()
    {
        var user = await AccountAsync();
        var oldId = Guid.NewGuid();
        await ManualTransactionAsync(user, oldId);

        await WithFreePlanFeatureOffAsync(SubscriptionFeatures.AiChat, async () =>
        {
            var response = await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/transactions/parse", user.Token, new { text = "cafe 30k", clientRequestId = oldId }));

            response.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
            (await ErrorCodeAsync(response)).Should().Be(SubscriptionErrorCodes.FeatureLocked);
        });

        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(0);
    }

    private async Task AssertOneTransactionAsync(Guid userId, Guid clientRequestId)
    {
        using var scope = _factory.Services.CreateScope();
        (await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Transactions.IgnoreQueryFilters().AsNoTracking()
            .CountAsync(t => t.UserId == userId && t.ClientRequestId == clientRequestId)).Should().Be(1);
    }
    /// <summary>
    /// Giữ lần lấy khoá ĐẦU TIÊN có tiền tố <paramref name="prefix"/> lại cho tới khi test cho chạy tiếp: mô phỏng request B đã tra (chưa có giao dịch) rồi dừng
    /// ngay trước bước lấy khoá, trong lúc request A chạy trọn và nhả khoá.
    /// </summary>
    private sealed class PausingCache(ICacheService inner, string prefix) : ICacheService
    {
        private int _paused;

        public TaskCompletionSource Paused { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Resume { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<T?> GetAsync<T>(string key, CancellationToken ct = default) => inner.GetAsync<T>(key, ct);
        public Task SetAsync<T>(string key, T value, TimeSpan ttl, CancellationToken ct = default) => inner.SetAsync(key, value, ttl, ct);
        public Task RemoveAsync(string key, CancellationToken ct = default) => inner.RemoveAsync(key, ct);
        public Task<string?> GetDeleteAsync(string key, CancellationToken ct = default) => inner.GetDeleteAsync(key, ct);

        public async Task<bool> SetIfNotExistsAsync(string key, string value, TimeSpan ttl, CancellationToken ct = default)
        {
            if (key.StartsWith(prefix, StringComparison.Ordinal) && Interlocked.Exchange(ref _paused, 1) == 0)
            {
                Paused.TrySetResult();
                await Resume.Task;
            }

            return await inner.SetIfNotExistsAsync(key, value, ttl, ct);
        }
    }

    private (HttpClient Client, PausingCache Cache) HostPausingLeasesOf(string channel)
    {
        PausingCache? cache = null;
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            cache = new PausingCache(new FinMate.Infrastructure.Caching.InMemoryCacheService(), $"client-request:{channel}:");
            services.RemoveAll<ICacheService>();
            services.AddSingleton<ICacheService>(cache);
        }));
        var client = host.CreateClient();
        return (client, cache!);
    }

    /// <summary>Greptile PR #47: B tra (chưa có), dừng trước khi lấy khoá; A chạy trọn, lưu, nhả khoá; B lấy được khoá thì phải tra lại và trả giao dịch của A.</summary>
    [Fact]
    public async Task Chat_ARequestThatTakesTheLeaseAfterAnotherFinished_ReturnsThatTransaction_WithoutTheAi()
    {
        var user = await AccountAsync();
        var text = AutoSaveText("chat-recheck");
        var id = Guid.NewGuid();
        var (client, cache) = HostPausingLeasesOf("chat");

        var late = ChatAsync(user, text, id, client);
        await cache.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var first = await DataAsync(await ChatAsync(user, text, id, client));
        cache.Resume.SetResult();
        var second = await DataAsync(await late);

        second.GetProperty("transaction").GetProperty("id").GetGuid().Should().Be(first.GetProperty("transaction").GetProperty("id").GetGuid());
        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(1);
    }

    [Fact]
    public async Task Voice_ARequestThatTakesTheLeaseAfterAnotherFinished_ReturnsThatTransaction_WithoutStt()
    {
        var user = await AccountAsync();
        var text = AutoSaveText("voice-recheck");
        _factory.Stt.Hear(user.Id, text);
        var id = Guid.NewGuid();
        var (client, cache) = HostPausingLeasesOf("voice");

        var late = VoiceAsync(user, id, client);
        await cache.Paused.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var first = await DataAsync(await VoiceAsync(user, id, client));
        cache.Resume.SetResult();
        var second = await DataAsync(await late);

        second.GetProperty("chat").GetProperty("transaction").GetProperty("id").GetGuid()
            .Should().Be(first.GetProperty("chat").GetProperty("transaction").GetProperty("id").GetGuid());
        _factory.Stt.CallsFor(user.Id).Should().Be(1);
        FakeAIServiceClient.ChatCallsFor(user.Id).Should().Be(1);
    }
}
