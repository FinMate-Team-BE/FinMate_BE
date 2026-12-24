using FinMate.Application.Common.Interfaces;
using FinMate.Application.DataRequests;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.DataRequests;

public class OpsDataRequestServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CompleteCases => UnitReportCaseData.Ids("Function166", typeof(OpsDataRequestServiceReportTests).FullName!);
    public static IEnumerable<object[]> RejectCases => UnitReportCaseData.Ids("Function167", typeof(OpsDataRequestServiceReportTests).FullName!);

    private static (ReportServiceMocks C, DataSubjectRequest Row) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var row = new DataSubjectRequest { Id = EntityId, AssigneeUserId = d.InputBool("assignedToActor") ? UserId : OtherId,
            Status = Enum.Parse<DataSubjectRequestStatus>(d.InputString("status")), Type = Enum.Parse<DataSubjectRequestType>(d.InputString("type")),
            RuleSnapshot = "{}", ReceivedAt = Now, AckDueAt = Now.AddDays(1), CompleteDueAt = Now.AddDays(20),
            DeletionRequestId = d.InputBool("linkedDeletion") ? OtherId : null };
        c.M<IOpsAccessService>().Setup(r => r.RequireAsync(UserId, OpsCapability.HandleDataRequests, It.IsAny<CancellationToken>())).ReturnsAsync(new User { Id = UserId, Role = UserRole.Staff });
        c.M<IDataSubjectRequestRepository>().Setup(r => r.GetAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("requestExists") ? row : null);
        c.M<IDataSubjectRequestRepository>().Setup(r => r.GetRowAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(new DataSubjectRequestRow(row, "Staff", null, false));
        c.M<IDataSubjectRequestRepository>().Setup(r => r.GetEventsAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<IDataSubjectRequestRepository>().Setup(r => r.GetLinkStateAsync(row, It.IsAny<CancellationToken>())).ReturnsAsync(Enum.Parse<DataRequestLinkState>(d.InputString("linkState")));
        return (c, row);
    }

    private async Task Run(string id, bool reject)
    {
        var d = UnitReportCaseData.Load(id); d.Record(output); var (c, row) = Arrange(d);
        var service = c.Create<OpsDataRequestService>();
        Func<Task> act = reject ? () => service.RejectAsync(UserId, EntityId, d.InputNullableString("outcome"), null)
            : () => service.CompleteAsync(UserId, EntityId, null);
        if (d.ExpectedString("outcome") != "Success") { await AssertErrorAsync(act, d); return; }
        await act(); row.Status.Should().Be(Enum.Parse<DataSubjectRequestStatus>(d.ExpectedString("status")));
        row.CompletedAt.Should().Be(Now); row.AcknowledgedAt.Should().Be(Now);
        c.M<IDataSubjectRequestRepository>().Verify(r => r.AddEvent(It.Is<DataSubjectRequestEvent>(e => e.RequestId == EntityId && e.ActorUserId == UserId)), Times.Once);
        c.M<IDataSubjectRequestRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(CompleteCases))]
    public Task Complete_ReportCase(string caseId) => Run(caseId, false);
    [Theory, MemberData(nameof(RejectCases))]
    public Task Reject_ReportCase(string caseId) => Run(caseId, true);
}
