using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Monitoring;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>Phase 98 (D14): mốc nào cần báo, và nội dung email không có dữ liệu của khách.</summary>
public class DataRequestDeadlineNotifierTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 5, 0, 0, TimeSpan.Zero);

    private static DataSubjectRequest Open(DateTimeOffset completeDue, DateTimeOffset? ackDue = null) => new()
    {
        Id = Guid.NewGuid(), Type = DataSubjectRequestType.Other, Status = DataSubjectRequestStatus.Open, CompleteDueAt = completeDue, AckDueAt = ackDue,
    };

    [Fact]
    public void DueSoon_ThenOverdue_EachOnce()
    {
        var request = Open(Now.AddHours(10));

        DataRequestDeadlineNotifier.AlertsFor(request, Now, 24).Should().ContainSingle(a => a.Kind == DataRequestAlertKind.DueSoon && a.Milestone == DataRequestMilestone.Complete);
        request.CompleteDueSoonNotifiedAt = Now;
        DataRequestDeadlineNotifier.AlertsFor(request, Now, 24).Should().BeEmpty();
        DataRequestDeadlineNotifier.AlertsFor(request, Now.AddHours(11), 24).Should().ContainSingle(a => a.Kind == DataRequestAlertKind.Overdue);
        request.CompleteOverdueNotifiedAt = Now.AddHours(11);
        DataRequestDeadlineNotifier.AlertsFor(request, Now.AddDays(3), 24).Should().BeEmpty();
    }

    [Fact]
    public void AnOverdueRequestNeverToldDueSoon_GetsOnlyTheOverdueAlert()
        => DataRequestDeadlineNotifier.AlertsFor(Open(Now.AddHours(-1)), Now, 24).Should().ContainSingle().Which.Kind.Should().Be(DataRequestAlertKind.Overdue);

    [Fact]
    public void TheAcknowledgementMilestone_CountsOnlyWhileTrackedAndPending()
    {
        var request = Open(Now.AddDays(9), ackDue: Now.AddHours(-2));

        DataRequestDeadlineNotifier.AlertsFor(request, Now, 24).Should().ContainSingle(a => a.Milestone == DataRequestMilestone.Acknowledge && a.Kind == DataRequestAlertKind.Overdue);
        request.AcknowledgedAt = Now.AddHours(-3);
        DataRequestDeadlineNotifier.AlertsFor(request, Now, 24).Should().BeEmpty();
    }

    [Fact]
    public void AClosedRequest_IsNeverAlerted()
    {
        var request = Open(Now.AddHours(-5));
        request.Status = DataSubjectRequestStatus.Completed;

        DataRequestDeadlineNotifier.AlertsFor(request, Now, 24).Should().BeEmpty();
    }

    [Fact]
    public void TheEmail_HasOnlyShortIdsTypesMilestonesAndVietnameseTimes()
    {
        var id = Guid.NewGuid();
        var (subject, body) = DataRequestDeadlineEmail.Build(
        [
            new DataRequestAlert(id, DataSubjectRequestType.Erasure, DataRequestMilestone.Complete, DataRequestAlertKind.Overdue, new DateTimeOffset(2026, 12, 21, 16, 59, 59, TimeSpan.Zero), null),
            new DataRequestAlert(Guid.NewGuid(), DataSubjectRequestType.Other, DataRequestMilestone.Acknowledge, DataRequestAlertKind.DueSoon, Now, null),
        ]);

        subject.Should().Be("FinMate: 1 yêu cầu dữ liệu cá nhân đã quá hạn");
        body.Should().Contain(id.ToString("N")[..8]).And.NotContain(id.ToString()).And.Contain("xoá dữ liệu · hoàn thành · hạn 23:59 21/12/2026 giờ VN");
        body.Should().Contain("Sắp tới hạn (1)").And.NotContain("@");
    }

    [Fact]
    public async Task WhenSavingTheDeliveryIncidentFails_TheGivenUpMilestoneStaysUnmarked_AndTheNextRunReportsItBeforeMarking()
    {
        // Review PR #43: sự cố phải được lưu TRƯỚC khi mốc bỏ cuộc bị ghi "đã báo", nếu không lượt dừng giữa hai bước làm mất sự cố.
        var assignee = new DataRequestStaffRecipient(Guid.NewGuid(), "nv@finmate.local", UserRole.Staff);
        var row = Open(Now.AddHours(-30));   // quá hạn từ 30 giờ trước: đã hết alertRetryHours (24)
        row.AssigneeUserId = assignee.UserId;
        var requests = new Mock<IDataSubjectRequestRepository>();
        requests.Setup(r => r.ListNeedingAlertsAsync(It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync([row]);
        requests.Setup(r => r.ListStaffRecipientsAsync(It.IsAny<IReadOnlyCollection<UserRole>>(), It.IsAny<CancellationToken>())).ReturnsAsync([assignee]);
        requests.Setup(r => r.TryLeaseAlertsAsync(row.Id, It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        requests.Setup(r => r.GetUntrackedAsync(row.Id, It.IsAny<CancellationToken>())).ReturnsAsync(row);
        var access = new Mock<IOpsAccessService>();
        access.Setup(a => a.HasAsync(It.IsAny<UserRole>(), It.IsAny<OpsCapability>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        var email = new Mock<IEmailSender>();
        email.Setup(e => e.SendAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var order = new List<string>();
        var incidents = new Mock<IIncidentService>();
        incidents.SetupSequence(i => i.RaiseAsync(It.IsAny<IncidentSignal>(), It.IsAny<int>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("incident save failed"))
            .Returns(() => { order.Add("incident"); return Task.CompletedTask; });
        requests.Setup(r => r.MarkAlertSentAsync(row.Id, DataRequestAlertSlot.CompleteOverdue, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .Callback(() => order.Add("mark")).Returns(Task.CompletedTask);
        var notifier = new DataRequestDeadlineNotifier(requests.Object, access.Object, config.Object, email.Object, incidents.Object, NullLogger<DataRequestDeadlineNotifier>.Instance);

        var failing = () => notifier.RunAsync(Now);
        await failing.Should().ThrowAsync<InvalidOperationException>();
        order.Should().BeEmpty("sự cố chưa lưu được thì mốc không được ghi đã báo");
        requests.Verify(r => r.ReleaseAlertLeaseAsync(row.Id, It.IsAny<CancellationToken>()), Times.Once, "khoá vẫn được bỏ");

        await notifier.RunAsync(Now.AddHours(1));
        order.Should().Equal("incident", "mark");
    }
}
