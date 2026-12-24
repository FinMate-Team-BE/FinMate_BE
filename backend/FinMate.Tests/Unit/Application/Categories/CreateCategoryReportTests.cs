using FinMate.Application.Categories.Commands;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using FluentValidation;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Categories;

public class CreateCategoryReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function184", typeof(CreateCategoryReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId"));
        Mock<ICategoryRepository> repository = new(); Category? added = null;
        repository.Setup(x => x.ExistsBySlugAsync(userId, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);
        repository.Setup(x => x.AddAsync(It.IsAny<Category>(), It.IsAny<CancellationToken>()))
            .Callback<Category, CancellationToken>((c, _) => added = c).Returns(Task.CompletedTask);
        CreateCategoryCommand command = new(userId, d.InputString("name"), d.InputNullableString("iconName"), d.InputNullableString("color"),
            d.InputNullableString("kind"), null, d.InputNullableLong("suggestedBudgetCents"), d.InputBool("isFavorite"));
        CreateCategoryCommandHandler handler = new(repository.Object, new CreateCategoryCommandValidator());
        Func<Task<CategoryDto>> act = () => handler.HandleAsync(command);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        if (d.ExpectedString("outcome") == "Success")
        {
            CategoryDto dto = await act(); added.Should().NotBeNull();
            AssertCreated(d, added!, dto, userId, before);
            repository.Verify(x => x.ExistsBySlugAsync(userId, d.ExpectedString("slug"), It.IsAny<CancellationToken>()), Times.Once);
            repository.Verify(x => x.AddAsync(added!, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            var error = await act.Should().ThrowAsync<ValidationException>();
            error.Which.Errors.Should().Contain(x => x.PropertyName == d.ExpectedString("validationField"));
        }
        repository.VerifyNoOtherCalls();
    }

    private static void AssertCreated(UnitReportCaseData d, Category added, CategoryDto dto, Guid userId, DateTimeOffset before)
    {
        string? color = d.Expected.GetProperty("color").GetString();
        long? budget = d.Expected.GetProperty("budget").ValueKind == System.Text.Json.JsonValueKind.Null ? null : d.Expected.GetProperty("budget").GetInt64();
        added.UserId.Should().Be(userId); added.IsSystem.Should().BeFalse();
        added.Name.Should().Be(d.ExpectedString("name")); dto.Name.Should().Be(added.Name);
        added.Slug.Should().Be(d.ExpectedString("slug")); dto.Slug.Should().Be(added.Slug);
        added.IconName.Should().Be(d.InputNullableString("iconName")); dto.IconName.Should().Be(added.IconName);
        added.Color.Should().Be(color); dto.Color.Should().Be(color);
        added.Kind.Should().Be("expense"); dto.Kind.Should().Be("expense");
        added.ParentCategoryId.Should().BeNull(); dto.ParentCategoryId.Should().BeNull();
        added.SuggestedBudgetCents.Should().Be(budget); dto.SuggestedBudgetCents.Should().Be(budget);
        added.IsFavorite.Should().BeFalse(); dto.IsFavorite.Should().BeFalse();
        added.CreatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
        added.UpdatedAt.Should().Be(added.CreatedAt);
    }
}
