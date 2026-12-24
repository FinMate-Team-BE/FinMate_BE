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

public class GroupBudgetServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid CategoryId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid BudgetId = Guid.Parse("77777777-7777-7777-7777-777777777777");

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function313", typeof(GroupBudgetServiceReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function314", typeof(GroupBudgetServiceReportTests).FullName!);

    private static long L(UnitReportCaseData d, string k) => d.Input.GetProperty(k).GetInt64();

    private static ReportServiceMocks Arrange(UnitReportCaseData d)
    {
        var c = new ReportServiceMocks();
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, GroupPermission.ManageBudgets, It.IsAny<CancellationToken>()));
        if (d.InputBool("canManage")) setup.ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, new GroupMember { UserId = UserId }, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));
        return c;
    }

    private static void AssertDto(GroupBudgetDto dto, UnitReportCaseData d)
    {
        dto.LimitCents.Should().Be(d.Expected.GetProperty("limitCents").GetInt64());
        dto.SpentCents.Should().Be(d.Expected.GetProperty("spentCents").GetInt64());
        dto.PercentUsed.Should().Be(d.Expected.GetProperty("percentUsed").GetInt32());
        dto.IsOverLimit.Should().Be(d.Expected.GetProperty("isOverLimit").GetBoolean());
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d);
        var scope = d.InputString("scope");
        Guid? cat = scope is "system" or "personal" or "both" ? CategoryId : null;
        Guid? gcat = scope is "group" or "missingGroup" or "both" ? CategoryId : null;
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(CategoryId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Category { Id = CategoryId, Name = "Ăn uống", IsSystem = scope != "personal" });
        c.M<IGroupFinanceRepository>().Setup(r => r.GetCategoryAsync(EntityId, CategoryId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(scope == "group" ? new GroupCategory { Id = CategoryId, Name = "Điện nước" } : null);
        c.M<IGroupFinanceRepository>().Setup(r => r.BudgetExistsAsync(EntityId, cat, gcat, It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("budgetExists"));
        c.M<IGroupFinanceRepository>().Setup(r => r.SumGroupNetSpendAsync(It.IsAny<FinMate.Application.Budgets.GroupSpendScope>(),
            It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<CancellationToken>())).ReturnsAsync(L(d, "spentCents"));

        var act = () => c.Create<GroupBudgetService>().CreateAsync(new CreateGroupBudgetCommand(UserId, EntityId, cat, gcat, L(d, "limitCents")));
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        AssertDto(await act(), d);
        c.M<IGroupFinanceRepository>().Verify(r => r.AddBudget(It.IsAny<Budget>()), Times.Once);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task UpdateLimit_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d);
        c.M<IGroupFinanceRepository>().Setup(r => r.GetBudgetAsync(EntityId, BudgetId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("budgetExists") ? new Budget { Id = BudgetId, GroupId = EntityId, LimitCents = 1_000_000 } : null);
        var period = new BudgetPeriod { BudgetId = BudgetId, LimitCents = 1_000_000, AlertT1SentAt = Now, AlertT2SentAt = Now };
        period.SetNetSpend(L(d, "spentCents"));
        c.M<IBudgetRepository>().Setup(r => r.GetPeriodAsync(BudgetId, It.IsAny<DateTimeOffset>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("periodExists") ? period : null);

        var act = () => c.Create<GroupBudgetService>().UpdateLimitAsync(new UpdateGroupBudgetCommand(UserId, EntityId, BudgetId, L(d, "limitCents")));
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        AssertDto(await act(), d);
        if (d.InputBool("periodExists"))
        {
            (period.AlertT1SentAt is null).Should().Be(d.Expected.GetProperty("t1Reopened").GetBoolean());
            (period.AlertT2SentAt is null).Should().Be(d.Expected.GetProperty("t2Reopened").GetBoolean());
        }
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
