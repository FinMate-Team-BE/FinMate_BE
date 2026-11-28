using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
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
}
