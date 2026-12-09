using FinMate.Application.Categories;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit.Abstractions;

namespace FinMate.Tests.Unit.Application.Categories;

public class CategoryRulesReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function183", typeof(CategoryRulesReportTests).FullName!);

    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ResolveParentAsync_ReportCase(string caseId)
    {
        UnitReportCaseData d = UnitReportCaseData.Load(caseId); d.Record(output);
        using CancellationTokenSource cancellation = new();
        Guid? parentId = d.InputNullableString("parentId") is { } id ? Guid.Parse(id) : null;
        Mock<ICategoryRepository> repository = new();
        if (parentId is { } requested)
        {
            Category? parent = d.InputBool("parentExists") ? new Category
            {
                Id = requested, IsSystem = d.InputBool("isSystem"), IsActive = d.InputBool("isActive"),
                UserId = d.InputNullableString("parentUserId") is { } owner ? Guid.Parse(owner) : null,
            } : null;
            repository.Setup(x => x.GetByIdAsync(requested, cancellation.Token)).ReturnsAsync(parent);
        }
        Func<Task<Category?>> act = () => CategoryRules.ResolveParentAsync(repository.Object, parentId, true, cancellation.Token);
        if (d.ExpectedString("outcome") == "Success")
        {
            Guid? result = (await act())?.Id;
            result.Should().Be(d.Expected.GetProperty("parentId").ValueKind == System.Text.Json.JsonValueKind.Null ? null : Guid.Parse(d.ExpectedString("parentId")));
        }
        else
        {
            var error = await act.Should().ThrowAsync<BusinessRuleException>();
            error.Which.ErrorCode.Should().Be(d.ExpectedString("errorCode"));
        }
        if (parentId is { } value) repository.Verify(x => x.GetByIdAsync(value, cancellation.Token), Times.Once);
        repository.VerifyNoOtherCalls();
    }
}
