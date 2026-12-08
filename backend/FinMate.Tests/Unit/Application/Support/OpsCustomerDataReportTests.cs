using FinMate.Application.Admin.SystemConfig;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Application.Support;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Support;

public class OpsCustomerDataReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> RequestCases => UnitReportCaseData.Ids("Function423", typeof(OpsCustomerDataReportTests).FullName!);
    public static IEnumerable<object[]> DraftCases => UnitReportCaseData.Ids("Function424", typeof(OpsCustomerDataReportTests).FullName!);

    private static readonly Guid TicketId = Guid.Parse("55555555-5555-5555-5555-555555555555");
    private static readonly Guid AccountId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid CategoryId = Guid.Parse("88888888-8888-8888-8888-888888888888");
    private static readonly Guid RequestId = Guid.Parse("99999999-9999-9999-9999-999999999999");

    private static ReportServiceMocks Mocks(UnitReportCaseData d, List<SupportAccessGrant> grants)
    {
        var c = new ReportServiceMocks { Document = new SystemConfigDocument { Features = new FeatureSettings { Support = d.InputBool("supportOn") } } };
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, It.IsAny<OpsCapability>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.Staff } : throw new ForbiddenException("no"));
        var ticket = d.InputString("ticket");
        c.M<ISupportRepository>().Setup(r => r.GetByIdAsync(TicketId, It.IsAny<CancellationToken>())).ReturnsAsync(ticket switch
        {
            "missing" => null,
            "unassigned" => new SupportTicket { Id = TicketId, RequesterUserId = OtherId, Status = SupportTicketStatus.InProgress },
            "closed" => new SupportTicket { Id = TicketId, RequesterUserId = OtherId, AssigneeUserId = UserId, Status = SupportTicketStatus.Closed },
            _ => new SupportTicket { Id = TicketId, RequesterUserId = OtherId, AssigneeUserId = UserId, Status = SupportTicketStatus.InProgress },
        });
        var customer = d.InputString("customer");
        c.M<IUserRepository>().Setup(r => r.GetByIdAsync(OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(customer == "missing" ? null : new User { Id = OtherId, IsLocked = customer == "locked" });
        c.M<ISupportRepository>().Setup(r => r.ListGrantsAsync(TicketId, It.IsAny<CancellationToken>())).ReturnsAsync(grants);
        return c;
    }

    [Theory, MemberData(nameof(RequestCases))]
    public async Task RequestAccess_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var now = DateTimeOffset.UtcNow;
        var pending = d.InputString("pending") switch
        {
            "live" => new SupportAccessGrant { Id = Guid.NewGuid(), Status = SupportAccessStatus.Pending, RequestExpiresAt = now.AddHours(2) },
            "expired" => new SupportAccessGrant { Id = Guid.NewGuid(), Status = SupportAccessStatus.Pending, RequestExpiresAt = now.AddMinutes(-1) },
            _ => null,
        };
        var c = Mocks(d, pending is null ? [] : [pending]);
        SupportAccessGrant? added = null;
        c.M<ISupportRepository>().Setup(r => r.AddGrant(It.IsAny<SupportAccessGrant>())).Callback<SupportAccessGrant>(g => added = g);
        var scopes = (SupportAccessScope)d.Input.GetProperty("scopes").GetInt64();
        var len = (int)d.Input.GetProperty("reasonLength").GetInt64();

        var act = () => c.Create<OpsCustomerDataService>().RequestAccessAsync(UserId, TicketId, scopes, len < 0 ? null : new string('r', len), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            added.Should().NotBeNull();
            added!.Status.Should().Be(SupportAccessStatus.Pending);
            added.Scopes.Should().Be(scopes);
            added.RequestExpiresAt.Should().BeCloseTo(DateTimeOffset.UtcNow.AddHours(24), TimeSpan.FromMinutes(1));
            if (pending is not null) { pending.Status.Should().Be(SupportAccessStatus.Revoked); }
            c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsCustomerDataRequested, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
            c.M<IPushNotificationService>().Verify(p => p.NotifyAsync(OtherId, It.IsAny<string>(), It.IsAny<string>(), It.IsAny<IReadOnlyDictionary<string, string>?>(), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
        }
    }

    [Theory, MemberData(nameof(DraftCases))]
    public async Task CreateDraft_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var now = DateTimeOffset.UtcNow;
        var grantState = d.InputString("grant");
        var grant = new SupportAccessGrant
        {
            Id = Guid.NewGuid(),
            RequestedByUserId = grantState == "otherActor" ? EntityId : UserId,
            Status = SupportAccessStatus.Approved,
            Scopes = grantState == "noDraft" ? SupportAccessScope.Transactions : SupportAccessScope.Draft,
            ExpiresAt = grantState == "expired" ? now.AddMinutes(-1) : now.AddHours(5),
            FinancialAccountId = grantState == "noAccount" ? null : AccountId,
        };
        var c = Mocks(d, grantState == "none" ? [] : [grant]);
        c.M<IFinancialAccountRepository>().Setup(r => r.GetByIdAsync(AccountId, OtherId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("accountExists") ? new FinancialAccount { Id = AccountId, UserId = OtherId } : null);
        var cat = d.InputString("category");
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(CategoryId, It.IsAny<CancellationToken>())).ReturnsAsync(cat switch
        {
            "system" => new Category { Id = CategoryId, Name = "Food", IsActive = true },
            "custom" => new Category { Id = CategoryId, Name = "Mine", IsActive = true, UserId = OtherId },
            "inactive" => new Category { Id = CategoryId, Name = "Old", IsActive = false },
            _ => null,
        });
        c.M<ITransactionRepository>().Setup(r => r.GetByClientRequestIdAsync(OtherId, RequestId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("replay") ? new Transaction { Id = EntityId, UserId = OtherId } : null);
        Transaction? added = null;
        c.M<ITransactionRepository>().Setup(r => r.AddAsync(It.IsAny<Transaction>(), It.IsAny<CancellationToken>())).Callback<Transaction, CancellationToken>((t, _) => added = t);
        var merchant = (int)d.Input.GetProperty("merchantLength").GetInt64();
        var input = new SupportDraftInput(
            d.Input.GetProperty("amountCents").GetInt64(),
            Enum.Parse<TransactionType>(d.InputString("type")),
            now.AddHours(d.Input.GetProperty("hoursAhead").GetInt64()),
            cat == "none" ? null : CategoryId,
            merchant < 0 ? null : new string('m', merchant),
            null,
            d.InputBool("withRequestId") ? RequestId : null);

        var act = () => c.Create<OpsCustomerDataService>().CreateDraftAsync(UserId, TicketId, input, null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var result = await act();
            result.AlreadyExisted.Should().Be(d.Expected.GetProperty("alreadyExisted").GetBoolean());
            if (result.AlreadyExisted)
            {
                result.TransactionId.Should().Be(EntityId);
                added.Should().BeNull();
            }
            else
            {
                added!.Status.Should().Be(TransactionStatus.Draft);
                added.Source.Should().Be(TransactionSource.Support);
                added.UserId.Should().Be(OtherId);
                added.FinancialAccountId.Should().Be(AccountId);
                added.SupportTicketId.Should().Be(TicketId);
                c.M<IAuditLogService>().Verify(a => a.LogAsync(AuditEvents.OpsDraftTransactionCreated, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), Times.Once);
            }
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
        }
    }
}
