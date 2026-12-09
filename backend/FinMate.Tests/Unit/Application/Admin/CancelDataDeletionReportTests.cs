using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class CancelDataDeletionReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function391", typeof(CancelDataDeletionReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Cancel_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var state = d.InputString("request");
        var user = new User { Id = OtherId, Email = "a@b.test", DisplayName = "A", DeletedAt = Now.AddDays(-1) };
        var request = new DataDeletionRequest { Id = EntityId, UserId = OtherId, Status = state == "missing" ? DataDeletionStatus.Pending : Enum.Parse<DataDeletionStatus>(state), RequestedAt = Now.AddDays(-1) };
        c.M<IDataDeletionRequestRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(state == "missing" ? null : request);
        c.M<IUserRepository>().Setup(r => r.GetByIdIncludingDeletedAsync(OtherId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("userExists") ? user : null);
        var reason = d.Input.TryGetProperty("reasonLength", out var len) ? new string('r', len.GetInt32()) : d.InputString("reason");

        var act = () => c.Create<CancelDataDeletionRequestCommandHandler>().HandleAsync(new CancelDataDeletionRequestCommand(UserId, EntityId, reason == "null" ? null : reason, "127.0.0.1"));

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            var changed = d.Expected.GetProperty("changed").GetBoolean();
            dto.Status.Should().Be(DataDeletionStatus.Cancelled);
            (user.DeletedAt is null).Should().Be(changed);
            c.M<IDataSubjectRequestLedger>().Verify(l => l.WithdrawErasureAsync(EntityId, UserId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
            c.M<IDataDeletionRequestRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.AdminDataDeletionCancelled, UserId, "127.0.0.1", It.IsAny<object?>(), It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            user.DeletedAt.Should().NotBeNull();
            c.M<IDataDeletionRequestRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
