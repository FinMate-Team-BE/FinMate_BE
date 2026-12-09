using FinMate.Application.Categories.Commands;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Categories;

public class SetCategoryHiddenReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function185", typeof(SetCategoryHiddenReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId")); Guid categoryId = Guid.Parse(d.InputString("categoryId"));
        Category? category = d.InputBool("categoryExists") ? new Category
        {
            Id = categoryId, IsSystem = true, IsActive = d.InputBool("isActive"), Slug = "food",
            UserId = d.InputBool("hasOwner") ? userId : null,
        } : null;
        Mock<ICategoryRepository> repository = new();
        repository.Setup(x => x.GetByIdAsync(categoryId, It.IsAny<CancellationToken>())).ReturnsAsync(category);
        SetCategoryHiddenCommandHandler handler = new(repository.Object);
        Func<Task> act = () => handler.HandleAsync(new(userId, categoryId, d.InputBool("hidden")));
        await act.Should().ThrowAsync<NotFoundException>();
        repository.Verify(x => x.GetByIdAsync(categoryId, It.IsAny<CancellationToken>()), Times.Once);
        repository.VerifyNoOtherCalls();
    }
}
