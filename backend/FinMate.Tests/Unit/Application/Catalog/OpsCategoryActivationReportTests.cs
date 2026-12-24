using FinMate.Application.Admin.Commands;
using FinMate.Application.Catalog;
using FinMate.Application.Common;
using FinMate.Application.Common.Exceptions;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Common.Models;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Catalog;

public class OpsCategoryActivationReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function457", typeof(OpsCategoryActivationReportTests).FullName!);

    [Theory, MemberData(nameof(Cases))]
    public async Task SetActivation_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        c.M<IOpsAccessService>().Setup(a => a.RequireAsync(UserId, OpsCapability.MaintainCatalog, It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => d.InputBool("allowed") ? new User { Id = UserId, Role = UserRole.Staff } : throw new ForbiddenException("no"));
        var slug = d.InputString("slug");
        var owner = d.InputString("owner");
        c.M<ICategoryRepository>().Setup(r => r.GetByIdAsync(EntityId, It.IsAny<CancellationToken>()))
            .ReturnsAsync(owner == "missing" ? null : new Category { Id = EntityId, Slug = slug, UserId = owner == "user" ? OtherId : null });
        var isActive = d.InputBool("isActive");
        var dto = new AdminCategoryDto(EntityId, "Danh mục", slug, null, isActive, Now, Now);
        c.M<ISetSystemCategoryActivationCommandHandler>().Setup(h => h.HandleAsync(It.IsAny<SetSystemCategoryActivationCommand>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(dto);

        var act = () => c.Create<OpsCatalogService>().SetCategoryActivationAsync(UserId, EntityId, isActive, "127.0.0.1");

        if (d.ExpectedString("outcome") == "Success")
        {
            (await act()).Should().BeSameAs(dto);
            c.M<ISetSystemCategoryActivationCommandHandler>().Verify(h => h.HandleAsync(
                new SetSystemCategoryActivationCommand(UserId, EntityId, isActive, "127.0.0.1", AuditChannel.Ops), It.IsAny<CancellationToken>()), Times.Once);
        }
        else
        {
            await AssertErrorAsync(act, d);
            c.M<ISetSystemCategoryActivationCommandHandler>().Verify(h => h.HandleAsync(It.IsAny<SetSystemCategoryActivationCommand>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
