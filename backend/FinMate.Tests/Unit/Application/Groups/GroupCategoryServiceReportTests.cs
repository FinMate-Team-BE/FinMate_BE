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

public class GroupCategoryServiceReportTests(ITestOutputHelper output)
{
    private static readonly Guid CategoryId = Guid.Parse("44444444-4444-4444-4444-444444444444");
    private static readonly Guid AccountId = Guid.Parse("55555555-5555-5555-5555-555555555555");

    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function315", typeof(GroupCategoryServiceReportTests).FullName!);
    public static IEnumerable<object[]> DeleteCases => UnitReportCaseData.Ids("Function316", typeof(GroupCategoryServiceReportTests).FullName!);
    public static IEnumerable<object[]> RuleCases => UnitReportCaseData.Ids("Function317", typeof(GroupCategoryServiceReportTests).FullName!);

    private static string Text(UnitReportCaseData d, string key, string lengthKey)
        => d.Input.TryGetProperty(lengthKey, out var n) ? new string('q', n.GetInt32()) : d.InputString(key);

    private static ReportServiceMocks Arrange(UnitReportCaseData d, GroupPermission needed)
    {
        var c = new ReportServiceMocks();
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireAsync(EntityId, UserId, needed, It.IsAny<CancellationToken>()));
        if (d.InputBool("allowed")) setup.ReturnsAsync(new GroupAccess(new Group { Id = EntityId }, new GroupMember { UserId = UserId }, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));
        return c;
    }

    private static async Task<bool> ErrorAsync(Func<Task> act, UnitReportCaseData d, ReportServiceMocks c)
    {
        if (d.ExpectedString("outcome") == "Success") return false;
        await AssertErrorAsync(act, d);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
        return true;
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d, GroupPermission.ManageCategories);
        c.M<IGroupFinanceRepository>().Setup(r => r.CategorySlugExistsAsync(EntityId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("slugExists"));
        var icon = Text(d, "iconName", "iconLength");
        var act = () => c.Create<GroupCategoryService>().CreateAsync(new CreateGroupCategoryCommand(UserId, EntityId, Text(d, "name", "nameLength"), icon == "null" ? null : icon));
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.Name.Should().Be(d.ExpectedString("name"));
        dto.Slug.Should().Be(d.ExpectedString("slug"));
        c.M<IGroupFinanceRepository>().Verify(r => r.AddCategory(It.IsAny<GroupCategory>()), Times.Once);
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(DeleteCases))]
    public async Task Delete_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d, GroupPermission.ManageCategories);
        var category = new GroupCategory { Id = CategoryId, GroupId = EntityId, Name = "Điện nước" };
        c.M<IGroupFinanceRepository>().Setup(r => r.GetCategoryAsync(EntityId, CategoryId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("categoryExists") ? category : null);
        c.M<IGroupFinanceRepository>().Setup(r => r.CategoryHasActiveBudgetAsync(CategoryId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(d.InputBool("hasActiveBudget"));
        var act = () => c.Create<GroupCategoryService>().DeleteAsync(EntityId, UserId, CategoryId);
        if (await ErrorAsync(act, d, c)) return;
        await act();
        category.DeletedAt.Should().NotBeNull();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory, MemberData(nameof(RuleCases))]
    public async Task CreateRule_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output); var c = Arrange(d, GroupPermission.ShareTransactions);
        var account = d.InputString("account"); var categoryOwner = d.InputString("categoryOwner");
        Guid? accountId = account == "none" ? null : AccountId;
        Guid? categoryId = categoryOwner == "none" ? null : CategoryId;
        c.M<IFinancialAccountRepository>().Setup(r => r.GetByIdAsync(AccountId, UserId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(account == "own" ? new FinancialAccount { Id = AccountId, UserId = UserId } : null);
        Category? category = categoryOwner switch
        {
            "system" => new Category { Id = CategoryId, UserId = null },
            "own" => new Category { Id = CategoryId, UserId = UserId },
            "other" => new Category { Id = CategoryId, UserId = OtherId },
            _ => null,
        };
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(CategoryId, It.IsAny<CancellationToken>())).ReturnsAsync(category);
        var act = () => c.Create<GroupCategoryService>().CreateRuleAsync(EntityId, UserId, accountId, categoryId);
        if (await ErrorAsync(act, d, c)) return;
        var dto = await act();
        dto.FinancialAccountId.Should().Be(accountId);
        dto.CategoryId.Should().Be(categoryId);
        c.M<IGroupFinanceRepository>().Verify(r => r.AddRule(It.Is<GroupShareRule>(x => x.UserId == UserId && x.GroupId == EntityId)), Times.Once);
    }
}
