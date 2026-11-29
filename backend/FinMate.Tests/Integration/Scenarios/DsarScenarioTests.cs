using System.Net;
using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Monitoring;
using FinMate.Application.Ops;
using FinMate.Application.Transactions;
using FinMate.Domain.Enums;
using FinMate.Infrastructure.BackgroundJobs;
using FinMate.Tests.Integration.Controllers;
using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace FinMate.Tests.Integration.Scenarios;

/// <summary>ai-service giả điều khiển được cho kịch bản xoá: mỗi lời gọi xoá mẫu huấn luyện đi qua <see cref="OnTrainingErase"/>.</summary>
public sealed class DsarScenarioFactory : DataExportApiFactory
{
    public Func<Guid, Task<bool>> OnTrainingErase { get; set; } = _ => Task.FromResult(true);

    public List<Guid> TrainingErased { get; } = [];

    public Mock<IItemMemoryService> ItemMemory { get; } = new();

    public RecordingEmailSender StaffEmail { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        ItemMemory.Setup(m => m.EraseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var training = new Mock<ITrainingSampleService>();
        training.Setup(t => t.EraseAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .Returns((Guid userId, CancellationToken _) =>
            {
                lock (TrainingErased)
                {
                    TrainingErased.Add(userId);
                }

                return OnTrainingErase(userId);
            });
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<ITrainingSampleService>();
            services.AddSingleton(training.Object);
            services.RemoveAll<IItemMemoryService>();
            services.AddSingleton(ItemMemory.Object);
        });
    }
}

/// <summary>
/// Phase 98, Task 12. (a) theo S6: ai-service lỗi đêm 18 → sự cố mở sáng ngày 18 → đêm 19 thành công → sự cố tự đóng, xoá trước hạn,
/// không email sắp hạn nào sau khi dòng đã đóng. (c): Staff tạo tay từ email, ngày lễ chen giữa, sắp hạn tới người phụ trách, quá hạn tới
/// người phụ trách và OpsManager, không lộ email hay tên khách. (h): yêu cầu bị huỷ giữa lúc job chạy → không xoá ai.
/// </summary>
[Collection("Integration")]
public class DsarScenarioTests : IClassFixture<DsarScenarioFactory>
{
    private static readonly TimeSpan Vn = TimeSpan.FromHours(7);

    private readonly DsarScenarioFactory _factory;
    private readonly HttpClient _client;
    private readonly DataRequestTestKit _kit;

    public DsarScenarioTests(DsarScenarioFactory factory)
    {
        _factory = factory;
        _client = factory.CreateClient();
        _kit = new DataRequestTestKit(factory, _client);
        factory.OnTrainingErase = _ => Task.FromResult(true);
        factory.Clock.Shift = TimeSpan.Zero;
    }

    /// <summary>Đặt đồng hồ chung (job dùng nó) tới <paramref name="at"/>.</summary>
    private void At(DateTimeOffset at) => _factory.Clock.Shift = at - DateTimeOffset.UtcNow;

    private static DateTimeOffset VnTime(DateOnly day, int hour, int minute = 0) => new DateTimeOffset(day.Year, day.Month, day.Day, hour, minute, 0, Vn).ToUniversalTime();

    private async Task RunDeletionJobAsync()
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetRequiredService<DataDeletionJob>().RunAsync();
    }

    private async Task MonitorAsync(DateTimeOffset now)
    {
        using var scope = _factory.Services.CreateScope();
        await scope.ServiceProvider.GetServices<IMonitorSource>().OfType<DataDeletionMonitorSource>().Single().RunAsync(new MonitoringSettings(), now);
    }

    private async Task NotifyAsync(DateTimeOffset now)
    {
        using var scope = _factory.Services.CreateScope();
        var s = scope.ServiceProvider;
        await new DataRequestDeadlineNotifier(s.GetRequiredService<IDataSubjectRequestRepository>(), s.GetRequiredService<IOpsAccessService>(),
            s.GetRequiredService<ISystemConfigProvider>(), _factory.StaffEmail, s.GetRequiredService<IIncidentService>(), NullLogger<DataRequestDeadlineNotifier>.Instance).RunAsync(now);
    }

    private Task<bool> StuckIncidentOpenAsync()
        => _kit.InDbAsync(db => db.OpsIncidents.AnyAsync(i => i.Fingerprint == DataDeletionMonitorSource.Fingerprint && i.ResolvedAt == null));

    private Task<bool> UserExistsAsync(Guid id) => _kit.InDbAsync(db => db.Users.IgnoreQueryFilters().AnyAsync(u => u.Id == id));

    private async Task<LoanTestApi> RequestDeletionAsync()
    {
        var api = await new LoanTestApi(_factory, _client).SignUpAsync();
        await api.ExpectAsync(HttpMethod.Delete, "/api/v1/auth/account", new { password = "Password123!" }, HttpStatusCode.OK);
        return api;
    }

    [Fact]
    public async Task A_ErasureFailsOnNight18_IncidentOpensThatMorning_Night19Succeeds_IncidentCloses_OnTime_NoLateDueSoonEmail()
    {
        var manager = await _kit.AccountAsync(UserRole.OpsManager);
        var api = await RequestDeletionAsync();
        var deletion = await _kit.DeletionOfAsync(api.UserId);
        var row = await _kit.LedgerForDeletionAsync(deletion.Id);
        var shortId = row.Id.ToString("N")[..8];
        var day = FinMate.Application.Common.VietnamTime.DateOf(row.ReceivedAt);
        deletion.ScheduledHardDeleteAt.Should().Be(LegalDeadlineCalculator.EndOfDay(day.AddDays(17)));
        row.CompleteDueAt.Should().Be(LegalDeadlineCalculator.EndOfDay(day.AddDays(20)));

        try
        {
            // Đêm ngày 18 (03:00 VN): ai-service lỗi → giữ người dùng.
            _factory.OnTrainingErase = _ => Task.FromResult(false);
            At(VnTime(day.AddDays(18), 3));
            await RunDeletionJobAsync();
            (await UserExistsAsync(api.UserId)).Should().BeTrue();

            // Sáng ngày 18 (04:00 VN): sự cố mở sau lần thất bại đầu tiên (S6). Hạn còn hơn 24 giờ nên chưa có email sắp hạn.
            await MonitorAsync(VnTime(day.AddDays(18), 4));
            (await StuckIncidentOpenAsync()).Should().BeTrue();
            await NotifyAsync(VnTime(day.AddDays(18), 4));
            _factory.StaffEmail.Sent.Should().NotContain(m => m.Body.Contains(shortId));

            // Đêm ngày 19: thành công.
            _factory.OnTrainingErase = _ => Task.FromResult(true);
            At(VnTime(day.AddDays(19), 3));
            await RunDeletionJobAsync();
            (await UserExistsAsync(api.UserId)).Should().BeFalse();

            // Sáng ngày 19: sự cố tự đóng.
            await MonitorAsync(VnTime(day.AddDays(19), 4));
            (await StuckIncidentOpenAsync()).Should().BeFalse();

            var closed = await _kit.LedgerForDeletionAsync(deletion.Id);
            closed.Status.Should().Be(DataSubjectRequestStatus.Completed);
            closed.CompletedAt.Should().BeOnOrBefore(closed.CompleteDueAt);

            // Ngày 20, trong 24 giờ trước hạn và sau hạn: dòng đã đóng nên không email nào nhắc tới nó.
            await NotifyAsync(VnTime(day.AddDays(20), 12));
            await NotifyAsync(VnTime(day.AddDays(21), 9));
            _factory.StaffEmail.Sent.Should().NotContain(m => m.Body.Contains(shortId));
            _factory.StaffEmail.To(manager.Email).Should().NotContain(m => m.Body.Contains(shortId));
        }
        finally
        {
            _factory.Clock.Shift = TimeSpan.Zero;
            _factory.OnTrainingErase = _ => Task.FromResult(true);
        }
    }

    [Fact]
    public async Task H_ARequestCancelledWhileTheJobRuns_IsNotHardDeleted()
    {
        var first = await RequestDeletionAsync();
        var second = await RequestDeletionAsync();
        var firstDeletion = await _kit.DeletionOfAsync(first.UserId);
        var secondDeletion = await _kit.DeletionOfAsync(second.UserId);
        // Người thứ nhất có lịch sớm hơn: job xử lý theo lịch (rồi theo id), nên thứ tự là chắc chắn.
        await _kit.InDbAsync(db => db.DataDeletionRequests.Where(d => d.Id == firstDeletion.Id || d.Id == secondDeletion.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(d => d.ScheduledHardDeleteAt, d => d.Id == firstDeletion.Id
                ? DateTimeOffset.UtcNow.AddMinutes(-2) : DateTimeOffset.UtcNow.AddMinutes(-1))));
        var admin = await _kit.AdminAsync();

        // Trong lúc job đang gọi ai-service cho người thứ nhất, Admin huỷ yêu cầu của CẢ HAI.
        _factory.OnTrainingErase = async userId =>
        {
            if (userId == first.UserId)
            {
                foreach (var id in new[] { firstDeletion.Id, secondDeletion.Id })
                {
                    await _kit.ExpectAsync(HttpMethod.Post, $"/api/v1/admin/data-deletion-requests/{id}/cancel", admin.Token, new { reason = "đổi ý" }, HttpStatusCode.OK);
                }
            }

            return true;
        };
        lock (_factory.TrainingErased)
        {
            _factory.TrainingErased.Clear();
        }

        try
        {
            await RunDeletionJobAsync();
        }
        finally
        {
            _factory.OnTrainingErase = _ => Task.FromResult(true);
        }

        (await UserExistsAsync(first.UserId)).Should().BeTrue("huỷ giữa lúc gọi ai-service: ProcessDeletionAsync thấy không còn pending");
        (await UserExistsAsync(second.UserId)).Should().BeTrue();
        _factory.TrainingErased.Should().Contain(first.UserId, "khe hở đã biết: dữ liệu ở ai-service của người đang được xử lý vẫn bị xoá");
        _factory.TrainingErased.Should().NotContain(second.UserId, "người sau được đọc lại trạng thái trước khi gọi ai-service");
        (await _kit.LedgerForDeletionAsync(firstDeletion.Id)).Status.Should().Be(DataSubjectRequestStatus.Withdrawn);
        (await _kit.LedgerForDeletionAsync(secondDeletion.Id)).Status.Should().Be(DataSubjectRequestStatus.Withdrawn);
    }

    [Fact]
    public async Task C_StaffCreatesFromEmail_AHolidayInBetween_DueSoonToTheAssignee_OverdueToAssigneeAndManager_NoCustomerData()
    {
        // Thứ Sáu gần nhất đã qua (theo ngày VN) lúc 17:00, và thứ Hai ngay sau đó là ngày nghỉ.
        var today = FinMate.Application.Common.VietnamTime.DateOf(DateTimeOffset.UtcNow);
        var friday = today.AddDays(-1);
        while (friday.DayOfWeek != DayOfWeek.Friday)
        {
            friday = friday.AddDays(-1);
        }

        var monday = friday.AddDays(3);
        await _kit.SaveConfigAsync(new { dataRequests = new { holidays = new[] { new { name = "Ngày nghỉ thử", start = monday.ToString("yyyy-MM-dd"), end = monday.ToString("yyyy-MM-dd") } } } });
        var started = DateTimeOffset.UtcNow;
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var manager = await _kit.AccountAsync(UserRole.OpsManager);
        var customer = await _kit.AccountAsync(UserRole.User, u => u.DisplayName = "Khách Bí Mật Phase98");
        var receivedAt = VnTime(friday, 17);

        // Staff tra khách bằng email rồi tạo yêu cầu "other" với lúc khách gửi.
        var (lookup, lookupRaw) = await _kit.ExpectAsync(HttpMethod.Post, $"{DataRequestTestKit.Queue}/lookup-customer", staff.Token, new { email = customer.Email }, HttpStatusCode.OK);
        var (created, createdRaw) = await _kit.ExpectAsync(HttpMethod.Post, DataRequestTestKit.Queue, staff.Token,
            new { type = "other", channel = "email", receivedAt, customerUserId = lookup.GetProperty("userId").GetGuid() }, HttpStatusCode.Created);
        var request = created.GetProperty("request");
        var id = request.GetProperty("id").GetGuid();
        var shortId = id.ToString("N")[..8];
        var wednesday = friday.AddDays(5);
        request.GetProperty("ackDueAt").GetDateTimeOffset().Should().Be(LegalDeadlineCalculator.EndOfDay(wednesday),
            "thứ Bảy, Chủ nhật và thứ Hai nghỉ: ngày làm việc 1 là thứ Ba, 2 là thứ Tư");

        try
        {
            // Thứ Tư 12:00 VN, chưa ai tiếp nhận: sắp hạn → chỉ người phụ trách.
            await NotifyAsync(VnTime(wednesday, 12));
            _factory.StaffEmail.To(staff.Email).Should().ContainSingle(m => m.Body.Contains(shortId)).Which.Subject.Should().Contain("sắp tới hạn");
            _factory.StaffEmail.To(manager.Email).Should().NotContain(m => m.Body.Contains(shortId));

            // Thứ Năm 09:00 VN: quá hạn → người phụ trách và OpsManager.
            await NotifyAsync(VnTime(wednesday.AddDays(1), 9));
            _factory.StaffEmail.To(staff.Email).Should().Contain(m => m.Body.Contains(shortId) && m.Subject.Contains("quá hạn"));
            _factory.StaffEmail.To(manager.Email).Should().ContainSingle(m => m.Body.Contains(shortId)).Which.Subject.Should().Contain("quá hạn");

            var (detail, detailRaw) = await _kit.ExpectAsync(HttpMethod.Get, $"{DataRequestTestKit.Queue}/{id}", manager.Token, null, HttpStatusCode.OK);
            detail.GetProperty("request").GetProperty("customer").GetProperty("userId").GetGuid().Should().Be(customer.Id);

            // Không đâu có email hay tên khách: JSON, email, audit.
            var audits = (await _kit.InDbAsync(db => db.AuditLogs.AsNoTracking().Where(a => a.CreatedAt >= started && a.Metadata != null).Select(a => a.Metadata).ToListAsync())).Select(m => m!).ToList();
            var everything = new[] { lookupRaw, createdRaw, detailRaw }.Concat(_factory.StaffEmail.Sent.Select(m => m.Subject + m.Body)).Concat(audits).ToList();
            everything.Should().OnlyContain(text => !text.Contains(customer.Email, StringComparison.OrdinalIgnoreCase) && !text.Contains("Khách Bí Mật Phase98"));
        }
        finally
        {
            _factory.Clock.Shift = TimeSpan.Zero;
        }
    }
}
