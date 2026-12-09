using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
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

public class OpsDataRequestReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function435", typeof(OpsDataRequestReportTests).FullName!);
    public static IEnumerable<object[]> ClaimCases => UnitReportCaseData.Ids("Function436", typeof(OpsDataRequestReportTests).FullName!);
    public static IEnumerable<object[]> AckCases => UnitReportCaseData.Ids("Function437", typeof(OpsDataRequestReportTests).FullName!);

    private static readonly Guid TicketId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    private static ReportServiceMocks Mocks(UnitReportCaseData d, Func<DataSubjectRequest?> current)
    {
        var c = new ReportServiceMocks();
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.HandleDataRequests, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.Staff } : throw new ForbiddenException("no"));
        var repo = c.M<IDataSubjectRequestRepository>();
        repo.Setup(r => r.GetRowAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => current() is { } r ? new DataSubjectRequestRow(r, "Staff", "an.nguyen@gmail.com", false) : null);
        repo.Setup(r => r.GetEventsAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        return c;
    }

    private static string? N(string v) => v == "null" ? null : v;

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        DataSubjectRequest? added = null;
        var c = Mocks(d, () => added);
        var repo = c.M<IDataSubjectRequestRepository>();
        repo.Setup(r => r.Add(It.IsAny<DataSubjectRequest>())).Callback<DataSubjectRequest>(r => added = r);
        var customerState = d.InputString("customer");
        Guid? customerId = customerState switch { "self" => UserId, "none" => null, _ => OtherId };
        repo.Setup(r => r.FindCustomerAsync(OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customerState == "unknown" ? null : new DataRequestCustomer(OtherId, "an.nguyen@gmail.com", false));
        repo.Setup(r => r.FindCustomerAsync(UserId, It.IsAny<CancellationToken>())).ReturnsAsync(new DataRequestCustomer(UserId, "me@finmate.vn", false));
        repo.Setup(r => r.FindOpenAsync(It.IsAny<Guid>(), It.IsAny<DataSubjectRequestType>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("duplicateOpen") ? new DataSubjectRequest { Id = EntityId } : null);
        repo.Setup(r => r.FindOpenFromTicketAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("ticketRowOpen") ? new DataSubjectRequest { Id = EntityId } : null);
        repo.Setup(r => r.TrySaveStaffCreatedAsync(UserId, It.IsAny<DateTimeOffset>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new CountedAuditResult(!d.InputBool("rateLimited"), Now.AddMinutes(-30)));
        var ticket = d.InputString("ticket");
        c.M<ISupportRepository>().Setup(r => r.GetByIdAsync(TicketId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(ticket == "found" ? new SupportTicket { Id = TicketId, RequesterUserId = OtherId, CreatedAt = Now.AddDays(-2) } : null);
        var receivedDays = d.Input.GetProperty("receivedDaysAgo");
        DateTimeOffset? received = receivedDays.ValueKind == System.Text.Json.JsonValueKind.Number ? Now.AddDays(-receivedDays.GetDouble()) : null;
        var input = new CreateOpsDataRequest(N(d.InputString("type")), N(d.InputString("channel")), received, ticket == "none" ? null : TicketId, customerId);

        var act = () => c.Create<OpsDataRequestService>().CreateAsync(UserId, input, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            added.Should().NotBeNull();
            added!.Source.ToString().Should().Be(d.ExpectedString("source"));
            added.AssigneeUserId.Should().Be(UserId);
            added.AckDueAt.Should().NotBeNull();
            added.CompleteDueAt.Should().BeAfter(added.ReceivedAt);
            dto.Request.Type.Should().Be(d.ExpectedString("type"));
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsDataRequestCreated, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsDataRequestCreated, It.IsAny<Guid?>(), It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    private static DataSubjectRequest? Stored(UnitReportCaseData d)
    {
        var state = d.InputString("request");
        if (state == "missing") { return null; }
        return new DataSubjectRequest
        {
            Id = EntityId,
            UserId = d.InputString("owner") == "actor" ? UserId : OtherId,
            Type = DataSubjectRequestType.Other,
            Source = DataSubjectRequestSource.Staff,
            Status = state == "closed" ? DataSubjectRequestStatus.Completed : DataSubjectRequestStatus.Open,
            AssigneeUserId = d.InputString("assignee") switch { "actor" => UserId, "other" => Guid.NewGuid(), _ => null },
            ReceivedAt = Now.AddDays(-1),
            AckDueAt = d.Input.TryGetProperty("ackTracked", out var t) && !t.GetBoolean() ? null : Now.AddDays(1),
            AcknowledgedAt = d.Input.TryGetProperty("acknowledged", out var a) && a.GetBoolean() ? Now.AddHours(-1) : null,
            CompleteDueAt = Now.AddDays(9),
            RuleSnapshot = "{}",
        };
    }

    [Theory, MemberData(nameof(ClaimCases))]
    public async Task Claim_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var request = Stored(d);
        var c = Mocks(d, () => request);
        c.M<IDataSubjectRequestRepository>().Setup(r => r.GetAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(request);

        var act = () => c.Create<OpsDataRequestService>().ClaimAsync(UserId, EntityId, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            request!.AssigneeUserId.Should().Be(UserId);
            c.M<IDataSubjectRequestRepository>().Verify(r => r.AddEvent(It.Is<DataSubjectRequestEvent>(e => e.Kind == DataSubjectRequestEventKind.Claimed)), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsDataRequestClaimed, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IDataSubjectRequestRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }

    [Theory, MemberData(nameof(AckCases))]
    public async Task Acknowledge_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var request = Stored(d);
        var c = Mocks(d, () => request);
        c.M<IDataSubjectRequestRepository>().Setup(r => r.GetAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(request);

        var act = () => c.Create<OpsDataRequestService>().AcknowledgeAsync(UserId, EntityId, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            request!.AcknowledgedAt.Should().Be(Now);
            c.M<IDataSubjectRequestRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsDataRequestAcknowledged, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<IDataSubjectRequestRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
