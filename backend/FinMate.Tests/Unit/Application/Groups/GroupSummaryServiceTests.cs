using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Application.Groups.Bills;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FluentAssertions;
using Moq;
using Xunit;

namespace FinMate.Tests.Unit.Application.Groups;

/// <summary>Review lượt 2 PR #60 (F5): một nhóm đổi giữa lúc đọc danh sách và lúc lấy báo cáo không được làm cả trang lỗi.</summary>
public class GroupSummaryServiceTests
{
    private static readonly Guid Me = Guid.NewGuid();

    private static GroupWithMembership Membership(Guid groupId)
        => new(new Group { Id = groupId, Name = "N" }, new GroupMember { Id = Guid.NewGuid(), GroupId = groupId, UserId = Me, Role = GroupRole.Owner }, 1);

    private static GroupMonthlyReportDto Report(long spent) => new(2026, 12, spent, 0, [], []);

    [Fact]
    public async Task AGroupThatTurnsForbiddenOrGoneMidRequest_IsLeftOutOfTheTotal()
    {
        var forbidden = Guid.NewGuid();
        var gone = Guid.NewGuid();
        var visible = Guid.NewGuid();
        var groups = new Mock<IGroupRepository>();
        groups.Setup(g => g.ListForUserAsync(Me, It.IsAny<CancellationToken>()))
            .ReturnsAsync([Membership(forbidden), Membership(gone), Membership(visible)]);
        var bills = new Mock<IGroupBillRepository>();
        bills.Setup(b => b.LoadDebtRowsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync(new GroupDebtRows([], []));
        var reports = new Mock<IGroupReportService>();
        reports.Setup(r => r.GetMonthlyAsync(forbidden, Me, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ForbiddenException("x"));
        reports.Setup(r => r.GetMonthlyAsync(gone, Me, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new NotFoundException("Group", gone));
        reports.Setup(r => r.GetMonthlyAsync(visible, Me, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Report(30_000));

        var summary = await new GroupSummaryService(groups.Object, bills.Object, reports.Object).GetAsync(Me, null, null);

        summary.TotalSpentCents.Should().Be(30_000);
        summary.ActiveGroupCount.Should().Be(3);
    }

    [Fact]
    public async Task AnyOtherFailureStillSurfaces()
    {
        var groupId = Guid.NewGuid();
        var groups = new Mock<IGroupRepository>();
        groups.Setup(g => g.ListForUserAsync(Me, It.IsAny<CancellationToken>())).ReturnsAsync([Membership(groupId)]);
        var reports = new Mock<IGroupReportService>();
        reports.Setup(r => r.GetMonthlyAsync(groupId, Me, It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new InvalidOperationException("db down"));

        var act = () => new GroupSummaryService(groups.Object, new Mock<IGroupBillRepository>().Object, reports.Object).GetAsync(Me, null, null);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }
}
