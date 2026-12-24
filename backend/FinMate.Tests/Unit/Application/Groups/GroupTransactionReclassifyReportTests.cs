using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Groups;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Groups;

public class GroupTransactionReclassifyReportTests(ITestOutputHelper output)
{
    private static readonly Guid TransactionId = Guid.Parse("77777777-7777-7777-7777-777777777777");
    private static readonly Guid OldCategory = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid NewCategory = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function332", typeof(GroupTransactionReclassifyReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task Reclassify_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var allowed = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, GroupPermission.ManageSharedTransactions, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) allowed.ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, new GroupMember { UserId = UserId }, GroupPermissions.All));
        else allowed.ThrowsAsync(new ForbiddenException("no"));

        var kind = d.InputString("transaction");
        var tx = new Transaction
        {
            Id = TransactionId, UserId = OtherId, GroupId = EntityId, GroupCategoryId = OldCategory, Status = TransactionStatus.Confirmed, AmountCents = 200_000,
            TransactionType = kind == "income" ? TransactionType.Credit : TransactionType.Debit,
            Relation = kind == "refund" ? TransactionRelation.Refund : null,
        };
        c.M<IGroupFinanceRepository>().Setup(r => r.GetSharedTransactionAsync(EntityId, TransactionId, It.IsAny<CancellationToken>())).ReturnsAsync(kind == "missing" ? null : tx);
        var target = d.InputString("target");
        Guid? newId = target == "none" ? null : NewCategory;
        c.M<IGroupFinanceRepository>().Setup(r => r.GetCategoryAsync(EntityId, NewCategory, It.IsAny<CancellationToken>()))
            .ReturnsAsync(target == "existing" ? new GroupCategory { Id = NewCategory, GroupId = EntityId } : null);
        var refund = new Transaction { Id = Guid.NewGuid(), UserId = OtherId, GroupId = EntityId, GroupCategoryId = OldCategory, Relation = TransactionRelation.Refund };
        c.M<ITransactionRepository>().Setup(r => r.ListRelatedAsync(OtherId, TransactionId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("hasRefund") ? [refund] : []);
        c.M<IGroupLedger>().Setup(r => r.ApplyAsync(tx, It.IsAny<Category?>(), It.IsAny<int>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);
        c.M<IGroupLedger>().Setup(r => r.RecomputeAsync(It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<GroupScopeTouch>>(), It.IsAny<CancellationToken>())).ReturnsAsync([]);

        var act = () => c.Create<GroupTransactionService>().ReclassifyAsync(EntityId, UserId, TransactionId, newId);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            tx.GroupCategoryId.Should().Be(OldCategory);
            return;
        }
        await act();
        tx.GroupCategoryId.Should().Be(newId);
        var path = d.ExpectedString("ledgerPath");
        c.M<IGroupLedger>().Verify(r => r.ApplyAsync(tx, It.IsAny<Category?>(), -1, It.IsAny<CancellationToken>()), path == "apply" ? Times.Once() : Times.Never());
        c.M<IGroupLedger>().Verify(r => r.ApplyAsync(tx, It.IsAny<Category?>(), 1, It.IsAny<CancellationToken>()), path == "apply" ? Times.Once() : Times.Never());
        c.M<IGroupLedger>().Verify(r => r.RecomputeAsync(It.IsAny<IReadOnlyCollection<Transaction>>(), It.IsAny<IReadOnlyCollection<GroupScopeTouch>>(), It.IsAny<CancellationToken>()),
            path == "recompute" ? Times.Once() : Times.Never());
        if (path == "recompute") refund.GroupCategoryId.Should().Be(newId);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
        c.M<IGroupLedger>().Verify(r => r.SendAlertsAsync(It.IsAny<IReadOnlyList<GroupBudgetAlert>>(), It.IsAny<CancellationToken>()), Times.Once);
    }
}
