using System.Net;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FinMate.Infrastructure.Persistence.Repositories;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Review 2026-12-01, G7: hai lần gửi cùng một thông báo cùng lúc từng cùng qua chốt tra hash và tạo hai log, hai nháp. Giờ
/// <c>(user_id, content_hash)</c> là duy nhất với mọi log không phải Ignored, và lượt thua trả về log của lượt thắng.
/// </summary>
[Collection("Integration")]
public class NotificationReplayRaceTests : IClassFixture<RefundApiFactory>
{
    private readonly RefundApiFactory _factory;
    private readonly BankBalanceApi _api;

    public NotificationReplayRaceTests(RefundApiFactory factory)
    {
        _factory = factory;
        _api = new BankBalanceApi(factory);
    }

    [Fact]
    public async Task ConcurrentUploadsOfOneNotification_CreateOneLogAndOneDraft()
    {
        var w = await _api.StartAsync();
        FakeAIServiceClient.SetScenario(BankBalanceApi.Vcb, new AnalyzeResponse(
            "financial", new ClassifierResult("financial", 0.97),
            new ExtractionResult(45_000, "debit", "Phở", "Giao dịch", DateTimeOffset.UtcNow, null, 0.95),
            new CategorizationResult("food", 0.95), new DuplicateResult(false, null), new ModelVersions("1", "1", "1"), 10));
        var body = new { packageName = BankBalanceApi.Vcb, notificationTitle = "VCB", notificationBody = $"-45,000 {Guid.NewGuid():N}", receivedAt = DateTimeOffset.UtcNow };

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => _api.Base.SendAsync(HttpMethod.Post, "/api/v1/notifications/analyze", w.S.Token, body)));

        responses.Select(r => r.StatusCode).Should().OnlyContain(c => c == HttpStatusCode.OK);
        (await _api.Base.WithDbAsync(db => db.NotificationLogs.CountAsync(l => l.UserId == w.UserId))).Should().Be(1);
        (await _api.Base.WithDbAsync(db => db.Transactions.CountAsync(t => t.UserId == w.UserId && t.AmountCents == 45_000))).Should().Be(1);
    }

    [Fact]
    public async Task TheLosingInsert_GetsTheWinnersLog()
    {
        var w = await _api.StartAsync();
        var hash = Guid.NewGuid().ToString("N");
        NotificationLog New() => new()
        {
            Id = Guid.NewGuid(), UserId = w.UserId, FinancialAccountId = w.Vcb, PackageName = BankBalanceApi.Vcb, ContentHash = hash,
            ReceivedAt = DateTimeOffset.UtcNow, Status = NotificationLogStatus.Pending, CreatedAt = DateTimeOffset.UtcNow,
        };
        var winner = New();

        (await AddAsync(winner)).Should().BeNull("lượt đầu được ghi");
        var existing = await AddAsync(New());

        existing.Should().NotBeNull();
        existing!.Id.Should().Be(winner.Id);
    }

    private async Task<NotificationLog?> AddAsync(NotificationLog log)
    {
        using var scope = _factory.Services.CreateScope();
        return await scope.ServiceProvider.GetRequiredService<INotificationLogRepository>().AddOrGetExistingAsync(log);
    }
}
