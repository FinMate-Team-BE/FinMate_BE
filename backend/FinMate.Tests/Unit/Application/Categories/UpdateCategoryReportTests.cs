using FinMate.Application.Admin.SystemConfig;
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

public class UpdateCategoryReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function186", typeof(UpdateCategoryReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task HandleAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        Guid userId = Guid.Parse(d.InputString("userId")); Guid id = Guid.Parse(d.InputString("categoryId"));
        Category category = new()
        {
            Id = id, UserId = userId, Name = "Old category", Slug = "stable-slug", IconName = "old_icon", Color = "#8FB3E0",
            Kind = "expense", ParentCategoryId = Guid.Parse(d.InputString("initialParentId")), SuggestedBudgetCents = 500000, IsFavorite = false,
        };
        Mock<ICategoryRepository> repository = new();
        repository.Setup(x => x.GetOwnedByUserAsync(id, userId, It.IsAny<CancellationToken>())).ReturnsAsync(category);
        Guid? parentId = d.InputNullableString("parentCategoryId") is { } value ? Guid.Parse(value) : null;
        if (parentId is { } p) repository.Setup(x => x.GetByIdAsync(p, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new Category { Id = p, IsSystem = true, IsActive = true });
        repository.Setup(x => x.UpdateAsync(category, It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        bool? favorite = d.Input.GetProperty("isFavorite").ValueKind == System.Text.Json.JsonValueKind.Null ? null : d.InputBool("isFavorite");
        UpdateCategoryCommand command = new(userId, id, d.InputString("name"), d.InputNullableString("iconName"),
            d.InputNullableString("color"), d.InputNullableString("kind"), parentId, d.InputNullableLong("suggestedBudgetCents"), favorite);
        UpdateCategoryCommandHandler handler = new(repository.Object, new UpdateCategoryCommandValidator(),
            // Phase 109: đặt nhóm cha cần cờ features.categoryHierarchy bật.
            Mock.Of<ISystemConfigProvider>(c => c.GetAsync(It.IsAny<CancellationToken>()) == Task.FromResult(new SystemConfigSnapshot(
                0, new SystemConfigDocument { Features = new FeatureSettings { CategoryHierarchy = true } }, null))));
        Func<Task<CategoryDto>> act = () => handler.HandleAsync(command);
        DateTimeOffset before = DateTimeOffset.UtcNow;
        if (d.ExpectedString("outcome") == "Success")
        {
            CategoryDto dto = await act(); AssertUpdated(d, category, dto, before);
            repository.Verify(x => x.GetOwnedByUserAsync(id, userId, It.IsAny<CancellationToken>()), Times.Once);
            if (parentId is { } parent) repository.Verify(x => x.GetByIdAsync(parent, It.IsAny<CancellationToken>()), Times.Exactly(2)); // xác thực cha, rồi kiểm cùng loại
            repository.Verify(x => x.UpdateAsync(category, It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            var error = await act.Should().ThrowAsync<ValidationException>();
            error.Which.Errors.Should().Contain(x => x.PropertyName == d.ExpectedString("validationField"));
        }
        repository.VerifyNoOtherCalls();
    }

    private static void AssertUpdated(UnitReportCaseData d, Category category, CategoryDto dto, DateTimeOffset before)
    {
        string? color = d.Expected.GetProperty("color").GetString();
        long budget = d.Expected.GetProperty("budget").GetInt64();
        Guid parent = Guid.Parse(d.ExpectedString("parentId"));
        category.Name.Should().Be(d.ExpectedString("name")); dto.Name.Should().Be(category.Name);
        category.Slug.Should().Be("stable-slug"); dto.Slug.Should().Be("stable-slug");
        category.IconName.Should().Be(d.InputNullableString("iconName")); dto.IconName.Should().Be(category.IconName);
        category.Color.Should().Be(color); dto.Color.Should().Be(color);
        category.Kind.Should().Be("expense"); dto.Kind.Should().Be("expense");
        category.ParentCategoryId.Should().Be(parent); dto.ParentCategoryId.Should().Be(parent);
        category.SuggestedBudgetCents.Should().Be(budget); dto.SuggestedBudgetCents.Should().Be(budget);
        category.IsFavorite.Should().Be(d.Expected.GetProperty("favorite").GetBoolean()); dto.IsFavorite.Should().Be(category.IsFavorite);
        category.UpdatedAt.Should().BeOnOrAfter(before).And.BeOnOrBefore(DateTimeOffset.UtcNow);
    }
}
