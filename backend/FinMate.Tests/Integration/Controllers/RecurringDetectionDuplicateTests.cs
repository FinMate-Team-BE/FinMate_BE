using FinMate.Application.Common;
using FinMate.Application.Forecasting;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>
/// Test trên máy 01/12: người dùng tự nhập "tiền nhà" không ghi người nhận, job đêm đọc lịch sử rồi tạo thêm "tiền nhà" thứ hai,
/// nên chi cố định và dự báo trừ tiền nhà hai lần.
/// </summary>
[Collection("Integration")]
public class RecurringDetectionDuplicateTests : IClassFixture<AuthApiFactory>
{
    private const long Rent = 5_000_000;

    private readonly AuthApiFactory _factory;
    private readonly TransferApi _api;

    public RecurringDetectionDuplicateTests(AuthApiFactory factory)
    {
        _factory = factory;
        _api = new TransferApi(factory);
    }

    [Theory]
    [InlineData("tiền nhà", false, 1)]       // trùng tên, kể cả khi không cùng danh mục
    [InlineData("Phòng trọ", true, 1)]       // khác tên nhưng cùng danh mục, đúng số tiền, cùng chu kỳ (BR-SAFE-26)
    [InlineData("gửi mẹ", false, 2)]         // không liên quan: không được che mất khoản phát hiện
    public async Task AManualItemWithoutAPayee_HidesOnlyTheSameBillFromDetection(string manualName, bool sameCategory, int expected)
    {
        var w = await _api.StartAsync(vcbBalance: 50_000_000);
        foreach (var daysAgo in new[] { 86, 56, 26 })
        {
            await _api.Base.SpendAsync(w.S, Rent, DateTimeOffset.UtcNow.AddDays(-daysAgo), w.S.Food, "tien nha");
        }

        await _api.Base.WithDbAsync(async db =>
        {
            var now = DateTimeOffset.UtcNow;
            db.RecurringItems.Add(new RecurringItem
            {
                Id = Guid.NewGuid(), UserId = w.UserId, Direction = RecurringDirection.Outflow, Name = manualName, CounterpartyKey = null,
                CategoryId = sameCategory ? w.S.Food : null, AmountCents = Rent, Cadence = RecurringCadence.Monthly,
                NextDueDate = VietnamTime.Today().AddDays(4), Status = RecurringStatus.Active, Source = RecurringSource.Manual,
                CreatedAt = now, UpdatedAt = now,
            });
            return await db.SaveChangesAsync();
        });

        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<IRecurringDetectionService>().RunForUserAsync(w.UserId);

        var items = await scope.ServiceProvider.GetRequiredService<FinMateDbContext>().RecurringItems.AsNoTracking()
            .Where(i => i.UserId == w.UserId).ToListAsync();
        items.Should().HaveCount(expected);
    }
}
