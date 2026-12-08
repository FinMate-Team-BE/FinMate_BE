using System.Text.Json;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Categories;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Admin;

/// <summary>
/// Review PR #64 (P2-4): bật hoặc tắt <c>features.categoryHierarchy</c> phải xếp hàng tính lại mọi kỳ ngân sách của cha có con,
/// đúng MỘT lần và sau khi phiên bản mới đã active. Đổi cấu hình khác thì không xếp hàng.
/// </summary>
public class CategoryHierarchyFlagRebuildTests
{
    private readonly Mock<ISystemConfigRepository> _repository = new();
    private readonly Mock<ICategoryHierarchyRebuildTrigger> _rebuild = new();

    private static string Json(bool hierarchy)
        => JsonSerializer.Serialize(Doc(hierarchy), new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private SystemConfigService Build(string activeJson)
    {
        _repository.Setup(r => r.GetActiveAsync(SystemConfigNames.App, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigVersion { Name = SystemConfigNames.App, Version = 1, Content = activeJson });
        _repository.Setup(r => r.TryActivateNextAsync(It.IsAny<SystemConfigVersion>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .Callback<SystemConfigVersion, int, CancellationToken>((next, expected, _) => next.Version = expected + 1)
            .ReturnsAsync(true);
        return new SystemConfigService(
            _repository.Object, Mock.Of<ISystemConfigProvider>(), new SystemConfigDocumentValidator(), Mock.Of<IAuditLogService>(),
            null, null, null, _rebuild.Object);
    }

    [Fact]
    public async Task Turning_the_flag_on_enqueues_one_rebuild_P2_4()
    {
        var service = Build(Json(hierarchy: false));

        await service.SaveAsync(Guid.NewGuid(), null, 1, Doc(hierarchy: true), "bật cây danh mục");

        _rebuild.Verify(r => r.Enqueue(true), Times.Once);
        _rebuild.Verify(r => r.Enqueue(false), Times.Never);
    }

    [Fact]
    public async Task Turning_the_flag_off_enqueues_one_rebuild_P2_4()
    {
        var service = Build(Json(hierarchy: true));

        await service.SaveAsync(Guid.NewGuid(), null, 1, Doc(hierarchy: false), "tắt cây danh mục");

        _rebuild.Verify(r => r.Enqueue(false), Times.Once);
        _rebuild.Verify(r => r.Enqueue(true), Times.Never);
    }

    [Fact]
    public async Task Saving_other_settings_with_the_flag_unchanged_enqueues_nothing_P2_4()
    {
        var service = Build(Json(hierarchy: true));

        await service.SaveAsync(Guid.NewGuid(), null, 1, Doc(hierarchy: true, maintenance: true), "bảo trì");

        _rebuild.Verify(r => r.Enqueue(It.IsAny<bool>()), Times.Never);
    }

    private static SystemConfigDocument Doc(bool hierarchy, bool maintenance = false)
        => new()
        {
            Features = new FeatureSettings { CategoryHierarchy = hierarchy },
            Maintenance = new MaintenanceSettings { Enabled = maintenance },
        };
}
