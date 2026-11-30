using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Reflection;
using System.Text.Json;
using FinMate.API.Controllers;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Subscriptions;
using FinMate.Domain.Entities;
using FinMate.Infrastructure.Persistence;
using FinMate.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Greptile PR #47 (lượt 3): STT / AI chỉ chạy khi request đang giữ một lượt. Filter luôn giữ một lượt (không tra giao dịch); handler quyết duy nhất một lần
/// bằng <c>ClientRequestReplay</c>: thấy giao dịch đã lưu thì trả nó và trả lại lượt; không thấy thì cần có lượt mới được gọi STT / AI.
/// </summary>
[Collection("Integration")]
public class SubscriptionTurnTests : IClassFixture<SubscriptionApiFactory>, IAsyncLifetime
{
    private const string Password = "Password123!";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private readonly SubscriptionApiFactory _factory;
    private readonly HttpClient _client;

    public SubscriptionTurnTests(SubscriptionApiFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
    }

    public async Task InitializeAsync() => await _factory.SetFeaturesAsync(subscriptions: true);

    public Task DisposeAsync() => Task.CompletedTask;

    private sealed record Account(Guid Id, string Token, Guid WalletId);

    private static string FeatureOf(bool voice) => voice ? SubscriptionFeatures.VoiceInput : SubscriptionFeatures.AiChat;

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
        await _client.PostAsJsonAsync("/api/v1/auth/register", new RegisterRequest(email, Password, "Turn Test"));
        var token = (await DataAsync(await _client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, Password)))).GetProperty("accessToken").GetString()!;
        var id = (await DataAsync(await _client.SendAsync(Request(HttpMethod.Get, "/api/v1/users/me", token)))).GetProperty("id").GetGuid();
        var wallet = await DataAsync(await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/financial-accounts", token, new { accountName = "Tien mat", accountType = "Cash", initialBalanceCents = 1_000_000 })));
        return new Account(id, token, wallet.GetProperty("id").GetGuid());
    }

    private async Task<Guid> ManualTransactionAsync(Account user, Guid clientRequestId)
        => (await DataAsync(await _client.SendAsync(Request(HttpMethod.Post, "/api/v1/transactions", user.Token, new
        {
            financialAccountId = user.WalletId, amountCents = 30_000, transactionType = "Debit", transactedAt = DateTimeOffset.UtcNow, clientRequestId,
        })))).GetProperty("id").GetGuid();

    private static string AutoSaveText()
    {
        var text = $"turn-test {Guid.NewGuid():N}";
        FakeAIServiceClient.SetChat(text, new ChatParseResponse("add_expense", null, new ChatParseEntry("expense", 45_000, text, null, "food", null, true, false), null, 5));
        return text;
    }

    /// <summary>Gửi chat hoặc voice. Voice: STT "nghe" ra <paramref name="text"/> (null = STT lỗi sau khi đã được gọi).</summary>
    private Task<HttpResponseMessage> SendAsync(bool voice, Account user, string? text, Guid? clientRequestId, HttpClient? client = null, string audioType = "audio/wav")
    {
        client ??= _client;
        if (!voice)
        {
            return client.SendAsync(Request(HttpMethod.Post, "/api/v1/transactions/chat", user.Token, new { text, clientRequestId }));
        }

        if (text is not null)
        {
            _factory.Stt.Hear(user.Id, text);
        }

        var form = new MultipartFormDataContent();
        var audio = new ByteArrayContent([0x52, 0x49, 0x46, 0x46, 0, 0, 0, 0, 0x57, 0x41, 0x56, 0x45]);
        audio.Headers.ContentType = new MediaTypeHeaderValue(audioType);
        form.Add(audio, "file", "a.wav");
        if (clientRequestId is { } id)
        {
            form.Add(new StringContent(id.ToString()), "clientRequestId");
        }

        var request = Request(HttpMethod.Post, "/api/v1/transactions/voice", user.Token);
        request.Content = form;
        return client.SendAsync(request);
    }

    private static Guid SavedId(bool voice, JsonElement data)
        => (voice ? data.GetProperty("chat") : data).GetProperty("transaction").GetProperty("id").GetGuid();

    private int SttCalls(Account user) => _factory.Stt.CallsFor(user.Id);

    private int AiCalls(Account user) => FakeAIServiceClient.ChatCallsFor(user.Id);

    private async Task<int> UsedAsync(Guid userId, string feature)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().SubscriptionUsages.AsNoTracking()
            .Where(u => u.UserId == userId && u.FeatureKey == feature).SumAsync(u => u.Used);
    }

    /// <summary>Đặt lượt đã dùng tháng này thật lớn: người dùng hết lượt.</summary>
    private async Task UseUpAsync(Guid userId, string feature)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<FinMateDbContext>();
        var (year, month) = FinMate.Application.Common.VietnamTime.YearMonthOf(DateTimeOffset.UtcNow);
        var monthStart = new DateOnly(year, month, 1);
        var row = await db.SubscriptionUsages.SingleOrDefaultAsync(u => u.UserId == userId && u.FeatureKey == feature && u.Month == monthStart);
        if (row is null)
        {
            db.SubscriptionUsages.Add(new SubscriptionUsage { UserId = userId, FeatureKey = feature, Month = monthStart, Used = 1_000_000 });
        }
        else
        {
            row.Used = 1_000_000;
        }

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Xoá (mềm) giao dịch đúng lúc handler tra theo <c>clientRequestId</c>, tức SAU khi filter đã chạy: lệnh tra đến từ <c>ClientRequestReplay</c> (nhìn
    /// stack) thì giao dịch bị xoá ngay trước đó. Chỉ một lần.
    /// </summary>
    public class DeleteBeforeHandlerLookup : DispatchProxy
    {
        private ITransactionRepository _inner = null!;
        private Func<Task>? _delete;

        public static ITransactionRepository Wrap(ITransactionRepository inner, Func<Task> delete)
        {
            var proxy = Create<ITransactionRepository, DeleteBeforeHandlerLookup>();
            var self = (DeleteBeforeHandlerLookup)(object)proxy;
            self._inner = inner;
            self._delete = delete;
            return proxy;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(ITransactionRepository.GetByClientRequestIdAsync) && _delete is { } delete
                && new StackTrace().ToString().Contains("ClientRequestReplay", StringComparison.Ordinal))
            {
                _delete = null;
                return DeleteThenAsync(delete, targetMethod, args);
            }

            return targetMethod.Invoke(_inner, args);
        }

        private async Task<Transaction?> DeleteThenAsync(Func<Task> delete, MethodInfo method, object?[]? args)
        {
            await delete();
            return await (Task<Transaction?>)method.Invoke(_inner, args)!;
        }
    }

    private HttpClient ClientDeletingBeforeHandlerLookup(Guid transactionId)
    {
        var host = _factory.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITransactionRepository>();
            services.AddScoped<TransactionRepository>();
            services.AddScoped<ITransactionRepository>(sp => DeleteBeforeHandlerLookup.Wrap(sp.GetRequiredService<TransactionRepository>(), async () =>
            {
                using var scope = _factory.Services.CreateScope();
                await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().Transactions.IgnoreQueryFilters()
                    .Where(t => t.Id == transactionId).ExecuteUpdateAsync(s => s.SetProperty(t => t.DeletedAt, DateTimeOffset.UtcNow));
            }));
        }));
        return host.CreateClient();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_TheTransactionDeletedBetweenFilterAndHandler_RunsSttAi_AndUsesExactlyOneTurn(bool voice)
    {
        var user = await AccountAsync();
        var id = Guid.NewGuid();
        var transaction = await ManualTransactionAsync(user, id);
        var client = ClientDeletingBeforeHandlerLookup(transaction);

        var response = await SendAsync(voice, user, $"turn-test reply {Guid.NewGuid():N}", id, client);

        response.IsSuccessStatusCode.Should().BeTrue(await response.Content.ReadAsStringAsync());
        AiCalls(user).Should().Be(1);
        (await UsedAsync(user.Id, FeatureOf(voice))).Should().Be(1, "AI đã chạy nên lượt bị trừ đúng một");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task B_ReplayingASavedRequest_ReturnsIt_WithoutSttAi_AndTheTurnCountIsUnchanged(bool voice)
    {
        var user = await AccountAsync();
        var text = AutoSaveText();
        var id = Guid.NewGuid();
        var saved = SavedId(voice, await DataAsync(await SendAsync(voice, user, text, id)));
        var used = await UsedAsync(user.Id, FeatureOf(voice));

        var again = await DataAsync(await SendAsync(voice, user, text, id));

        SavedId(voice, again).Should().Be(saved);
        (voice ? again.GetProperty("chat") : again).GetProperty("intent").GetString().Should().Be("replay");
        (await UsedAsync(user.Id, FeatureOf(voice))).Should().Be(used);
        AiCalls(user).Should().Be(1);
        SttCalls(user).Should().Be(voice ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task C_OutOfTurns_ReplayingASavedRequest_StillReturnsIt_Not429_AndRunsNoSttAi(bool voice)
    {
        var user = await AccountAsync();
        var text = AutoSaveText();
        var id = Guid.NewGuid();
        var saved = SavedId(voice, await DataAsync(await SendAsync(voice, user, text, id)));
        await UseUpAsync(user.Id, FeatureOf(voice));

        var again = await DataAsync(await SendAsync(voice, user, text, id));

        SavedId(voice, again).Should().Be(saved);
        AiCalls(user).Should().Be(1);
        SttCalls(user).Should().Be(voice ? 1 : 0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task D_OutOfTurns_AndTheTransactionDeletedBetweenFilterAndHandler_IsLimitReached_AndRunsNoSttAi(bool voice)
    {
        var user = await AccountAsync();
        var id = Guid.NewGuid();
        var transaction = await ManualTransactionAsync(user, id);
        await UseUpAsync(user.Id, FeatureOf(voice));
        var client = ClientDeletingBeforeHandlerLookup(transaction);

        var response = await SendAsync(voice, user, $"turn-test reply {Guid.NewGuid():N}", id, client);

        (await ErrorCodeAsync(response)).Should().Be(SubscriptionErrorCodes.LimitReached);
        AiCalls(user).Should().Be(0);
        SttCalls(user).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task E1_AnErrorBeforeSttAi_GivesTheTurnBack(bool voice)
    {
        var user = await AccountAsync();

        // Chat: câu quá 500 ký tự bị validator chặn trước AI. Voice: định dạng audio không nhận bị chặn trước STT.
        var response = voice
            ? await SendAsync(voice, user, "bất kỳ", Guid.NewGuid(), audioType: "audio/x-unknown")
            : await SendAsync(voice, user, new string('a', 501), Guid.NewGuid());

        response.IsSuccessStatusCode.Should().BeFalse();
        (await UsedAsync(user.Id, FeatureOf(voice))).Should().Be(0);
        AiCalls(user).Should().Be(0);
        SttCalls(user).Should().Be(0);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task E2_AnErrorAfterSttAiWasCalled_KeepsTheTurn(bool voice)
    {
        var user = await AccountAsync();
        var text = $"turn-test fail {Guid.NewGuid():N}";
        FakeAIServiceClient.SetChatFailure(text);

        // Chat: AI lỗi sau khi nhận lời gọi. Voice: STT chưa "nghe" gì cho người này nên lỗi sau khi được gọi.
        var response = await SendAsync(voice, user, voice ? null : text, Guid.NewGuid());

        response.IsSuccessStatusCode.Should().BeFalse();
        (voice ? SttCalls(user) : AiCalls(user)).Should().Be(1);
        (await UsedAsync(user.Id, FeatureOf(voice))).Should().Be(1, "STT / AI đã được gọi nên lượt không được trả lại");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task F_TwoParallelReplaysOfOneId_LeaveTheTurnCountUnchanged(bool voice)
    {
        var user = await AccountAsync();
        var text = AutoSaveText();
        var id = Guid.NewGuid();
        await DataAsync(await SendAsync(voice, user, text, id));
        var used = await UsedAsync(user.Id, FeatureOf(voice));

        var replies = await Task.WhenAll(SendAsync(voice, user, text, id), SendAsync(voice, user, text, id));

        replies.Should().OnlyContain(r => r.IsSuccessStatusCode);
        (await UsedAsync(user.Id, FeatureOf(voice))).Should().Be(used);
        AiCalls(user).Should().Be(1);
    }
}
