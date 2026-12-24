using FinMate.Application.Admin.Commands;
using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Domain.Entities;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Admin;

public class SystemCategoryReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> CreateCases => UnitReportCaseData.Ids("Function393", typeof(SystemCategoryReportTests).FullName!);
    public static IEnumerable<object[]> ActivationCases => UnitReportCaseData.Ids("Function395", typeof(SystemCategoryReportTests).FullName!);
    public static IEnumerable<object[]> UpdateCases => UnitReportCaseData.Ids("Function399", typeof(SystemCategoryReportTests).FullName!);

    private static string? Opt(string s) => s == "null" ? null : s;
    private static string? Text(UnitReportCaseData d, string key)
        => d.Input.TryGetProperty(key + "Length", out var len) ? new string('a', len.GetInt32()) : Opt(d.InputString(key));
    private static AuditChannel Channel(UnitReportCaseData d) => Enum.Parse<AuditChannel>(d.InputString("channel"));

    private static Category? Existing(string state) => state switch
    {
        "system" or "active" => new Category { Id = EntityId, Slug = "food", Name = "Ăn uống", IconName = "food", IsSystem = true, IsActive = true },
        "inactive" => new Category { Id = EntityId, Slug = "food", Name = "Ăn uống", IconName = "food", IsSystem = true, IsActive = false },
        "personal" => new Category { Id = EntityId, UserId = OtherId, Slug = "food", Name = "Ăn uống", IsActive = true },
        _ => null,
    };

    private static void VerifyAfterWrite(ReportServiceMocks c, UnitReportCaseData d, bool written)
    {
        var expectedEvent = written ? d.ExpectedString("audit") : null;
        c.M<IAuditLogService>().Verify(a => a.LogAsync(It.Is<string>(e => written && e == expectedEvent), UserId, It.IsAny<string?>(), It.IsAny<object?>(), It.IsAny<CancellationToken>()), written ? Times.Once() : Times.Never());
        c.M<IAiCategorySyncService>().Verify(s => s.TrySyncAsync(UserId, It.IsAny<string?>(), It.IsAny<CancellationToken>()), written ? Times.Once() : Times.Never());
    }

    [Theory, MemberData(nameof(CreateCases))]
    public async Task Create_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<ICategoryRepository>().Setup(r => r.ExistsBySlugAsync(null, It.IsAny<string>(), It.IsAny<CancellationToken>())).ReturnsAsync(d.InputBool("slugTaken"));
        Category? added = null;
        c.M<ICategoryRepository>().Setup(r => r.AddAsync(It.IsAny<Category>(), It.IsAny<CancellationToken>())).Callback<Category, CancellationToken>((x, _) => added = x);
        var command = new CreateSystemCategoryCommand(UserId, Text(d, "name")!, Text(d, "slug")!, Text(d, "iconName"), null, Channel(d));

        var act = () => c.Create<CreateSystemCategoryCommandHandler>().HandleAsync(command);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            added!.UserId.Should().BeNull();
            added.IsSystem.Should().BeTrue();
            added.IsActive.Should().BeTrue();
            added.Name.Should().Be(d.ExpectedString("name"));
            (added.IconName ?? "null").Should().Be(d.ExpectedString("iconName"));
            VerifyAfterWrite(c, d, true);
        }
        else
        {
            await AssertErrorAsync(act, d);
            added.Should().BeNull();
            VerifyAfterWrite(c, d, false);
        }
    }

    [Theory, MemberData(nameof(ActivationCases))]
    public async Task SetActivation_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var category = Existing(d.InputString("category"));
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(category);

        var act = () => c.Create<SetSystemCategoryActivationCommandHandler>().HandleAsync(new SetSystemCategoryActivationCommand(UserId, EntityId, d.InputBool("isActive"), null, Channel(d)));

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            category!.IsActive.Should().Be(d.InputBool("isActive"));
            var changed = d.Expected.GetProperty("changed").GetBoolean();
            c.M<ICategoryRepository>().Verify(r => r.UpdateAsync(category, It.IsAny<CancellationToken>()), changed ? Times.Once() : Times.Never());
            VerifyAfterWrite(c, d, changed);
        }
        else
        {
            await AssertErrorAsync(act, d);
            VerifyAfterWrite(c, d, false);
        }
    }

    [Theory, MemberData(nameof(UpdateCases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var category = Existing(d.InputString("category"));
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>())).ReturnsAsync(category);
        var command = new UpdateSystemCategoryCommand(UserId, EntityId, Text(d, "name"), Opt(d.InputString("slug")), Text(d, "iconName"), null, Channel(d));

        var act = () => c.Create<UpdateSystemCategoryCommandHandler>().HandleAsync(command);

        if (d.ExpectedString("outcome") == "Success")
        {
            await act();
            category!.Slug.Should().Be("food");
            category.Name.Should().Be(d.ExpectedString("name"));
            (category.IconName ?? "null").Should().Be(d.ExpectedString("iconName"));
            VerifyAfterWrite(c, d, true);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ICategoryRepository>().Verify(r => r.UpdateAsync(It.IsAny<Category>(), It.IsAny<CancellationToken>()), Times.Never);
            VerifyAfterWrite(c, d, false);
        }
    }
}
