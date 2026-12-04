using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Support;

/// <summary>Review độc lập PR #61 (P2-4): chỉ ghi dấu "đã báo" khi ca có người nhận hợp lệ; người phụ trách không còn nhận được thì báo người điều phối.</summary>
public class SupportOverdueNotifierTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(7));

    private readonly Mock<ISupportRepository> _support = new();
    private readonly Mock<IOpsNotificationService> _bell = new();
    private readonly Mock<IOpsNotificationRepository> _marks = new();
    private readonly SupportTicket _ticket = new()
    {
        Id = Guid.NewGuid(), RequesterUserId = Guid.NewGuid(), AssigneeUserId = Guid.NewGuid(), Priority = SupportTicketPriority.P2,
        FirstResponseDueAt = Now.AddMinutes(-5), ResolveDueAt = Now.AddDays(1),
    };

    public SupportOverdueNotifierTests()
    {
        _support.Setup(s => s.ListOverdueNotNotifiedAsync(Now, It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([_ticket]);
        _marks.Setup(m => m.TryMarkAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>())).ReturnsAsync(true);
    }

    private Task<int> RunAsync() => new SupportOverdueNotifier(_support.Object, _bell.Object, _marks.Object).NotifyAsync(Now);

    [Fact]
    public async Task AnAssigneeWhoCanStillReceive_IsTold_AndTheTicketIsMarked()
    {
        _bell.Setup(b => b.CanReceiveAsync(_ticket.AssigneeUserId!.Value, It.IsAny<CancellationToken>())).ReturnsAsync(true);

        (await RunAsync()).Should().Be(1);

        _bell.Verify(b => b.NotifyUserAsync(OpsNotificationType.TicketOverdue, _ticket.AssigneeUserId!.Value, It.IsAny<string>(), It.IsAny<string>(), "SupportTicket", _ticket.Id, It.IsAny<CancellationToken>()));
        _marks.Verify(m => m.TryMarkAsync(OpsNotificationMarkKinds.TicketOverdue, _ticket.Id, _ticket.FirstResponseDueAt, Now, It.IsAny<CancellationToken>()));
    }

    [Fact]
    public async Task AnAssigneeWhoCanNoLongerReceive_SendsItToTheDispatchers()
    {
        var dispatcher = Guid.NewGuid();
        _bell.Setup(b => b.CanReceiveAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _bell.Setup(b => b.ListRecipientsAsync(OpsCapability.ManageTickets, It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CancellationToken>())).ReturnsAsync([dispatcher]);

        (await RunAsync()).Should().Be(1);

        _bell.Verify(b => b.NotifyCapabilityAsync(OpsNotificationType.TicketOverdue, OpsCapability.ManageTickets, It.IsAny<string>(), It.IsAny<string>(), "SupportTicket", _ticket.Id,
            It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CancellationToken>()));
        _bell.Verify(b => b.NotifyUserAsync(It.IsAny<OpsNotificationType>(), It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task NobodyWhoCanReceive_LeavesTheTicketUnmarked_SoALaterRunCanReportIt()
    {
        _bell.Setup(b => b.CanReceiveAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        _bell.Setup(b => b.ListRecipientsAsync(OpsCapability.ManageTickets, It.IsAny<IReadOnlyCollection<Guid>?>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        (await RunAsync()).Should().Be(0);

        _marks.Verify(m => m.TryMarkAsync(It.IsAny<string>(), It.IsAny<Guid>(), It.IsAny<DateTimeOffset>(), It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), Times.Never);
    }
}
