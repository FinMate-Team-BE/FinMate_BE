using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Ops;
using FinMate.Domain.Enums;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Economics;
using FinMate.Domain.Entities;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Admin;

/// <summary>Lưu cấu hình là đăng ký lại lịch job ngay; cấu hình sai thì không đụng tới lịch.</summary>
public class SystemConfigServiceSchedulerTests
{
    private readonly Mock<ISystemConfigRepository> _repository = new();
    private readonly Mock<IEconomicFeedScheduler> _scheduler = new();

    private SystemConfigService Build()
    {
        _repository.Setup(r => r.TryActivateNextAsync(It.IsAny<SystemConfigVersion>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<SystemConfigVersion, int, CancellationToken>((next, expected, _) => next.Version = expected + 1)   // như repository thật
            .ReturnsAsync(true);
        return new SystemConfigService(_repository.Object, Mock.Of<ISystemConfigProvider>(), new SystemConfigDocumentValidator(), Mock.Of<IAuditLogService>(), _scheduler.Object);
    }

    [Fact]
    public async Task SavingAppliesTheNewScheduleRightAway()
    {
        var doc = new SystemConfigDocument { EconomicFeeds = new EconomicFeedsSettings { ScheduleDayOfMonth = 4, ScheduleHour = 7 } };

        await Build().SaveAsync(Guid.NewGuid(), null, 0, doc, "đổi lịch CPI");

        _scheduler.Verify(s => s.Apply(It.Is<EconomicFeedsSettings>(f => f.ScheduleDayOfMonth == 4 && f.ScheduleHour == 7)), Times.Once);
    }

    [Fact]
    public async Task AnInvalidDocumentNeverTouchesTheSchedule()
    {
        var doc = new SystemConfigDocument { EconomicFeeds = new EconomicFeedsSettings { ScheduleDayOfMonth = 31 } };

        var act = () => Build().SaveAsync(Guid.NewGuid(), null, 0, doc, "đổi lịch CPI");

        await act.Should().ThrowAsync<Exception>();
        _scheduler.Verify(s => s.Apply(It.IsAny<EconomicFeedsSettings>()), Times.Never);
    }

    /// <summary>
    /// Review độc lập PR #61 (P2-5): phiên bản mới đã kích hoạt rồi mới báo người soạn nháp dự báo. Đọc danh sách nháp hỏng thì lỗi chỉ được ghi log:
    /// cấu hình vẫn lưu, audit vẫn có, và lời gọi trả về bình thường (API 2xx), không phải 500 sau khi đã lưu.
    /// </summary>
    [Fact]
    public async Task ABrokenStaleDraftNotice_IsOnlyLogged_TheConfigIsSavedAndAudited()
    {
        var audit = new Mock<IAuditLogService>();
        _repository.Setup(r => r.TryActivateNextAsync(It.IsAny<SystemConfigVersion>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<SystemConfigVersion, int, CancellationToken>((next, expected, _) => next.Version = expected + 1)
            .ReturnsAsync(true);
        _repository.Setup(r => r.ListDraftsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<SystemConfigStatus?>(), It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));
        var service = new SystemConfigService(
            _repository.Object, Mock.Of<ISystemConfigProvider>(), new SystemConfigDocumentValidator(), audit.Object, null, Mock.Of<IOpsNotificationService>());

        var view = await service.SaveAsync(Guid.NewGuid(), null, 3, new SystemConfigDocument(), "đổi tham số");

        view.Version.Should().Be(4);
        audit.Verify(a => a.LogAsync(AuditEvents.AdminSystemConfigChanged, It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
