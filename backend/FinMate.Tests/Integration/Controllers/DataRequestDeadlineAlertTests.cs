using System.Net;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Ops;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace FinMate.Tests.Integration.Controllers;

/// <summary>Phase 98 (D14): ai nhận email sắp hạn / quá hạn, mỗi mốc một lần, gửi lỗi thì thử lại, không có dữ liệu của khách.</summary>
[Collection("Integration")]
public class DataRequestDeadlineAlertTests : IClassFixture<DataExportApiFactory>
{
    private readonly DataExportApiFactory _factory;
    private readonly DataRequestTestKit _kit;
    private readonly RecordingEmailSender _email = new();

    public DataRequestDeadlineAlertTests(DataExportApiFactory factory)
    {
        _factory = factory;
        _kit = new DataRequestTestKit(factory, factory.CreateClient());
    }

    private async Task RunAsync(DateTimeOffset now)
    {
        using var scope = _factory.Services.CreateScope();
        var services = scope.ServiceProvider;
        var notifier = new DataRequestDeadlineNotifier(services.GetRequiredService<IDataSubjectRequestRepository>(), services.GetRequiredService<IOpsAccessService>(),
            services.GetRequiredService<ISystemConfigProvider>(), _email, NullLogger<DataRequestDeadlineNotifier>.Instance);
        await notifier.RunAsync(now);
    }

    /// <summary>Yêu cầu <c>other</c> nhân viên tạo, nhận <paramref name="receivedAt"/>; trả id.</summary>
    private async Task<Guid> StaffRequestAsync(DataRequestTestKit.Account staff, Guid customerId, DateTimeOffset receivedAt)
    {
        var (created, _) = await _kit.ExpectAsync(HttpMethod.Post, DataRequestTestKit.Queue, staff.Token,
            new { type = "other", channel = "email", receivedAt, customerUserId = customerId }, HttpStatusCode.Created);
        return created.GetProperty("request").GetProperty("id").GetGuid();
    }

    [Fact]
    public async Task DueSoonGoesToTheAssignee_OverdueAlsoToManagers_EachOnce_WithoutCustomerData()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var manager = await _kit.AccountAsync(UserRole.OpsManager);
        var customer = await _kit.AccountAsync(UserRole.User);
        var id = await StaffRequestAsync(staff, customer.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == id));
        var shortId = id.ToString("N")[..8];

        await RunAsync(row.AckDueAt!.Value.AddHours(-2));
        _email.To(staff.Email).Should().ContainSingle().Which.Body.Should().Contain(shortId).And.Contain("tiếp nhận");
        _email.To(manager.Email).Where(m => m.Body.Contains(shortId)).Should().BeEmpty("sắp hạn chỉ tới người phụ trách");

        await RunAsync(row.AckDueAt!.Value.AddHours(-1));
        _email.To(staff.Email).Should().HaveCount(1, "mỗi mốc báo một lần");

        await RunAsync(row.AckDueAt!.Value.AddHours(1));
        _email.To(staff.Email).Should().HaveCount(2);
        _email.To(manager.Email).Where(m => m.Body.Contains(shortId)).Should().ContainSingle().Which.Subject.Should().Contain("quá hạn");
        _email.Sent.Should().OnlyContain(m => !m.Body.Contains(customer.Email) && !m.Body.Contains(customer.Id.ToString()));
    }

    [Fact]
    public async Task UnassignedDueSoon_GoesToComplianceHolders_AndAClosedRequestIsNeverAlerted()
    {
        var manager = await _kit.AccountAsync(UserRole.OpsManager);
        var api = await new LoanTestApi(_factory, _factory.CreateClient()).SignUpAsync();
        var exportId = await api.RequestExportAsync(_factory);
        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.ExportId == exportId));

        var shortId = row.Id.ToString("N")[..8];
        await RunAsync(row.CompleteDueAt.AddHours(-3));
        _email.To(manager.Email).Should().Contain(m => m.Body.Contains(shortId));

        await _factory.RunJobAsync(exportId);   // gói sẵn sàng → dòng đóng
        var before = _email.Sent.Count(m => m.Body.Contains(row.Id.ToString("N")[..8]));
        await RunAsync(row.CompleteDueAt.AddHours(5));
        _email.Sent.Count(m => m.Body.Contains(row.Id.ToString("N")[..8])).Should().Be(before, "dòng đã đóng không bị báo quá hạn");
    }

    [Fact]
    public async Task AFailedSend_IsRetriedOnTheNextRun()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await _kit.AccountAsync(UserRole.User);
        var id = await StaffRequestAsync(staff, customer.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var ackDue = await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.AckDueAt!.Value).SingleAsync());

        _email.Fail = true;
        await RunAsync(ackDue.AddHours(-2));
        (await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.AckDueSoonNotifiedAt).SingleAsync())).Should().BeNull();

        _email.Fail = false;
        await RunAsync(ackDue.AddHours(-1));
        var shortId = id.ToString("N")[..8];
        _email.To(staff.Email).Should().Contain(m => m.Body.Contains(shortId));
    }

    [Fact]
    public async Task AnInterruptedRun_MarksNothingItDidNotSend_AndTheNextRunSends()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await _kit.AccountAsync(UserRole.User);
        var id = await StaffRequestAsync(staff, customer.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var ackDue = await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.AckDueAt!.Value).SingleAsync());
        var shortId = id.ToString("N")[..8];

        _email.StopOnNextSend = true;
        var interrupted = () => RunAsync(ackDue.AddHours(-2));
        await interrupted.Should().ThrowAsync<OperationCanceledException>();

        var row = await _kit.InDbAsync(db => db.DataSubjectRequests.AsNoTracking().SingleAsync(r => r.Id == id));
        row.AckDueSoonNotifiedAt.Should().BeNull("chưa gửi được thì không ghi đã báo");
        row.AlertLeaseUntil.Should().BeNull("lượt bị ngắt vẫn bỏ khoá");

        await RunAsync(ackDue.AddHours(-1));
        _email.To(staff.Email).Should().ContainSingle(m => m.Body.Contains(shortId));
        (await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.AckDueSoonNotifiedAt).SingleAsync())).Should().NotBeNull();
    }

    [Fact]
    public async Task ALeaseLeftByAKilledWorker_BlocksOtherRuns_UntilItExpires()
    {
        var staff = await _kit.AccountAsync(UserRole.Staff);
        var customer = await _kit.AccountAsync(UserRole.User);
        var id = await StaffRequestAsync(staff, customer.Id, DateTimeOffset.UtcNow.AddHours(-1));
        var ackDue = await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id).Select(r => r.AckDueAt!.Value).SingleAsync());
        var shortId = id.ToString("N")[..8];
        var killedAt = ackDue.AddHours(-3);

        // Worker bị giết sau khi giữ khoá: khoá còn trong DB, không ô "đã báo" nào được ghi.
        await _kit.InDbAsync(db => db.DataSubjectRequests.Where(r => r.Id == id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.AlertLeaseUntil, killedAt + DataRequestDeadlineNotifier.LeaseDuration)));

        await RunAsync(killedAt.AddMinutes(5));
        _email.To(staff.Email).Should().NotContain(m => m.Body.Contains(shortId), "khoá còn hạn: một lượt khác có thể đang gửi");

        await RunAsync(killedAt + DataRequestDeadlineNotifier.LeaseDuration + TimeSpan.FromMinutes(1));
        _email.To(staff.Email).Should().ContainSingle(m => m.Body.Contains(shortId), "khoá hết hạn: email không bị mất");
    }
}
