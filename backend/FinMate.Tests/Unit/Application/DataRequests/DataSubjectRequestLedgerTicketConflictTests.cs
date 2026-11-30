using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.DataRequests;

/// <summary>PR #43 [P1] (1): hai ticket tạo cùng lúc; khi xử lý trùng chỉ mục mà dòng kia đã đóng thì ticket mới không được mất theo dõi hạn.</summary>
public class DataSubjectRequestLedgerTicketConflictTests
{
    private readonly Mock<IDataSubjectRequestRepository> _requests = new();
    private readonly DataSubjectRequestLedger _ledger;
    private readonly SupportTicket _ticket = new()
    {
        Id = Guid.NewGuid(), RequesterUserId = Guid.NewGuid(), Category = SupportTicketCategory.PersonalDataRequest, CreatedAt = DateTimeOffset.UtcNow,
    };

    public DataSubjectRequestLedgerTicketConflictTests()
    {
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>())).ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument(), null));
        _ledger = new DataSubjectRequestLedger(_requests.Object, config.Object);
    }

    [Fact]
    public async Task WhenTheCompetingRowIsAlreadyClosed_ThePendingRowIsKept_SoTheRetryRecordsTheTicket()
    {
        var pending = new DataSubjectRequest { Id = Guid.NewGuid(), UserId = _ticket.RequesterUserId, TicketId = _ticket.Id };
        _requests.Setup(r => r.FindOpenFromTicketAsync(_ticket.RequesterUserId, It.IsAny<CancellationToken>())).ReturnsAsync((DataSubjectRequest?)null);

        await _ledger.LinkToOpenTicketRowAsync(_ticket, pending);

        _requests.Verify(r => r.DiscardPending(It.IsAny<Guid>()), Times.Never, "không còn dòng mở nào để gom vào");
        _requests.Verify(r => r.AddEvent(It.IsAny<DataSubjectRequestEvent>()), Times.Never);
    }

    [Fact]
    public async Task WhenTheCompetingRowIsStillOpen_ThePendingRowIsDiscarded_AndTheTicketIsLinked()
    {
        var pending = new DataSubjectRequest { Id = Guid.NewGuid(), UserId = _ticket.RequesterUserId, TicketId = _ticket.Id };
        var open = new DataSubjectRequest { Id = Guid.NewGuid(), UserId = _ticket.RequesterUserId, Status = DataSubjectRequestStatus.Open };
        _requests.Setup(r => r.FindOpenFromTicketAsync(_ticket.RequesterUserId, It.IsAny<CancellationToken>())).ReturnsAsync(open);

        await _ledger.LinkToOpenTicketRowAsync(_ticket, pending);

        _requests.Verify(r => r.DiscardPending(pending.Id), Times.Once);
        _requests.Verify(r => r.AddEvent(It.Is<DataSubjectRequestEvent>(e => e.RequestId == open.Id && e.Kind == DataSubjectRequestEventKind.Linked)), Times.Once);
    }
}

/// <summary>PR #43 [P1] (1): dòng kia vừa đóng giữa hai bước thì ticket mới được lưu lại kèm dòng mới, không lưu ticket "trơ trọi".</summary>
public class SupportTicketCreateConflictTests
{
    [Fact]
    public async Task WhenTheConflictingRowIsGone_TheTicketIsSavedAgainWithItsOwnPendingRow()
    {
        var support = new Mock<ISupportRepository>();
        support.Setup(s => s.ListMessagesAsync(It.IsAny<Guid>(), false, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        support.Setup(s => s.ListAttachmentsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        var saves = 0;
        support.Setup(s => s.SaveChangesAsync(It.IsAny<CancellationToken>()))
            .Returns(() => ++saves == 1 ? Task.FromException(new InvalidOperationException("unique open ticket row")) : Task.CompletedTask);
        var config = new Mock<ISystemConfigProvider>();
        config.Setup(c => c.GetAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(new SystemConfigSnapshot(1, new SystemConfigDocument { Features = new FeatureSettings { Support = true } }, null));
        var pending = new DataSubjectRequest { Id = Guid.NewGuid() };
        var ledger = new Mock<IDataSubjectRequestLedger>();
        ledger.Setup(l => l.RecordTicketAsync(It.IsAny<SupportTicket>(), It.IsAny<CancellationToken>())).ReturnsAsync(pending);
        ledger.Setup(l => l.IsDuplicateOpenTicketRow(It.IsAny<Exception>())).Returns(true);
        ledger.Setup(l => l.LinkToOpenTicketRowAsync(It.IsAny<SupportTicket>(), pending, It.IsAny<CancellationToken>())).ReturnsAsync(false);
        var service = new FinMate.Application.Support.SupportTicketService(support.Object, config.Object, Mock.Of<IAttachmentProtector>(), ledger: ledger.Object);

        await service.CreateAsync(Guid.NewGuid(), SupportTicketCategory.PersonalDataRequest, "Dữ liệu", "Xin dữ liệu");

        saves.Should().Be(2, "lưu lại sau khi không gom được");
        ledger.Verify(l => l.LinkToOpenTicketRowAsync(It.IsAny<SupportTicket>(), pending, It.IsAny<CancellationToken>()), Times.Once);
    }
}
