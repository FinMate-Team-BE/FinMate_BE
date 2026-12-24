using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Application.Groups.Funds;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupFundEntryReportTests(ITestOutputHelper output)
{
    private static readonly Guid FundId = Guid.Parse("66666666-6666-6666-6666-666666666666");
    private static readonly Guid EntryId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function304", typeof(GroupFundEntryReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function305", typeof(GroupFundEntryReportTests).FullName!);
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function306", typeof(GroupFundEntryReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    private static (ReportServiceMocks C, GroupFund Fund, GroupFundEntry Entry) Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var permissions = d.InputString("role") == "manager" ? GroupPermissions.All : GroupPermission.ViewOverview | GroupPermission.RecordFundEntries;
        var access = new GroupAccess(new Group { Id = EntityId }, new GroupMember { GroupId = EntityId, UserId = UserId, Role = GroupRole.Member }, permissions);
        c.M<IGroupAccessService>().Setup(r => r.RequireMemberAsync(EntityId, UserId, It.IsAny<CancellationToken>())).ReturnsAsync(access);
        c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, It.IsAny<GroupPermission>(), It.IsAny<CancellationToken>()))
            .Returns((Guid _, Guid _, GroupPermission p, CancellationToken _) => access.Has(p)
                ? Task.FromResult(access) : throw new FinMate.Application.Common.Exceptions.ForbiddenException("no"));
        var fund = new GroupFund { Id = FundId, GroupId = EntityId, BalanceCents = L(d, "fundBalanceCents"), ArchivedAt = d.InputBool("archived") ? Now : null };
        c.M<IGroupFundRepository>().Setup(r => r.GetAsync(EntityId, FundId, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("fundExists") ? fund : null);
        var entry = new GroupFundEntry
        {
            Id = EntryId, FundId = FundId, GroupId = EntityId, MemberUserId = d.InputString("entryOwner") == "me" ? UserId : OtherId,
            Kind = Enum.Parse<GroupFundEntryKind>(d.InputString("entryKind")), AmountCents = L(d, "entryAmountCents"), TransactedAt = Now,
            Origin = Enum.Parse<GroupFundEntryOrigin>(d.InputString("entryOrigin")), DeletedAt = d.InputBool("entryDeleted") ? Now : null,
        };
        c.M<IGroupFundRepository>().Setup(r => r.GetEntryAsync(FundId, EntryId, It.IsAny<CancellationToken>())).ReturnsAsync(entry);
        c.M<IGroupFundRepository>().Setup(r => r.GetEntryViewAsync(FundId, It.IsAny<Guid>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((Guid _, Guid id, CancellationToken _) => new GroupFundEntryView(id == EntryId ? entry : new GroupFundEntry { Id = id, FundId = FundId }, "Tôi", true, null, false));
        return (c, fund, entry);
    }

    private static async Task<bool> ErrorAsync(Func<Task> act, UnitReportCaseData d, ReportServiceMocks c)
    {
        if (d.ExpectedString("outcome") == "Success") return false;
        await AssertErrorAsync(act, d);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        return true;
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, fund, entry) = Arrange(d);
        var amount = L(d, "newAmountCents");
        var note = d.InputString("newNote");
        var command = new UpdateGroupFundEntryCommand(UserId, EntityId, FundId, EntryId, AmountCents: amount == 0 && entry.Kind != GroupFundEntryKind.Adjustment && !d.InputBool("sendZero") ? null : amount,
            Note: note == "keep" ? null : note);
        var act = () => c.Create<GroupFundEntryService>().UpdateAsync(command);
        if (await ErrorAsync(act, d, c)) return;
        var result = await act();
        fund.BalanceCents.Should().Be(d.Expected.GetProperty("fundBalanceCents").GetInt64());
        result.Fund.BalanceCents.Should().Be(fund.BalanceCents);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(DeleteCases))]
    public async Task Delete_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, fund, entry) = Arrange(d);
        var act = () => c.Create<GroupFundEntryService>().DeleteAsync(EntityId, UserId, FundId, EntryId);
        if (await ErrorAsync(act, d, c)) return;
        (await act()).BalanceCents.Should().Be(d.Expected.GetProperty("fundBalanceCents").GetInt64());
        entry.DeletedAt.Should().NotBeNull(); entry.DeletedByUserId.Should().Be(UserId);
        c.M<IAuditLogService>().Verify(a => a.LogAsync(It.IsAny<string>(), UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()),
            d.Expected.GetProperty("audited").GetBoolean() ? Times.Once() : Times.Never());
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var (c, fund, _) = Arrange(d);
        var kind = Enum.Parse<GroupFundEntryKind>(d.InputString("kind"));
        var note = d.InputString("note").Trim();
        Guid? requestId = d.InputBool("repeatRequest") ? Guid.NewGuid() : null;
        if (requestId is { } rid)
            c.M<IGroupFundRepository>().Setup(r => r.GetEntryByClientRequestAsync(FundId, UserId, rid, It.IsAny<CancellationToken>())).ReturnsAsync(new GroupFundEntry { Id = EntryId });
        var command = new CreateGroupFundEntryCommand(UserId, EntityId, FundId, kind, L(d, "amountCents"), Now,
            Note: note.Length == 0 ? null : note, MerchantName: d.InputBool("withMerchant") ? "Chợ" : null, ClientRequestId: requestId);
        var entryId = Guid.NewGuid();
        var act = () => c.Create<GroupFundEntryService>().CreateWithIdAsync(command, entryId);
        if (await ErrorAsync(act, d, c)) return;
        var result = await act();
        result.AlreadyExisted.Should().Be(requestId is not null);
        fund.BalanceCents.Should().Be(d.Expected.GetProperty("fundBalanceCents").GetInt64());
        c.M<IGroupFundRepository>().Verify(r => r.AddEntry(It.Is<GroupFundEntry>(e => e.Id == entryId && e.Kind == kind)), requestId is null ? Times.Once() : Times.Never());
    }
}
