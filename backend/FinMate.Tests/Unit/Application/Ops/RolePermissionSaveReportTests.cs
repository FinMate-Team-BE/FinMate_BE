using FinMate.Application.Common;
using FinMate.Application.Common.Interfaces;
using FinMate.Application.Ops;
using FinMate.Domain.Entities;
using FinMate.Domain.Enums;
using FinMate.Tests.Fixtures.UnitReport;
using FluentAssertions;
using Moq;
using Xunit;
using Xunit.Abstractions;
using static FinMate.Tests.Fixtures.UnitReport.ReportServiceMocks;

namespace FinMate.Tests.Unit.Application.Ops;

public class RolePermissionSaveReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function418", typeof(RolePermissionSaveReportTests).FullName!);

    private static IReadOnlyList<string> Names(string raw) => raw.Split('|', StringSplitOptions.RemoveEmptyEntries);

    [Theory, MemberData(nameof(Cases))]
    public async Task Save_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var repo = new Mock<IRolePermissionRepository>();
        var audit = new Mock<IAuditLogService>();
        var role = Enum.Parse<UserRole>(d.InputString("role"));
        var stored = Names(d.InputString("stored")).Aggregate(OpsCapability.None, (a, n) => a | Enum.Parse<OpsCapability>(n));
        repo.Setup(r => r.GetAsync(role, It.IsAny<CancellationToken>())).ReturnsAsync(new RolePermission { Role = role, Capabilities = (long)stored });
        var requested = d.InputString("capabilities");
        var len = (int)d.Input.GetProperty("reasonLength").GetInt64();

        var act = () => new RolePermissionService(repo.Object, audit.Object)
            .SaveAsync(UserId, role, requested == "null" ? null : Names(requested), len < 0 ? null : new string('r', len), null);

        if (d.ExpectedString("outcome") == "Success")
        {
            var dto = await act();
            dto.Editable.Should().BeTrue();
            string.Join("|", dto.Capabilities.OrderBy(x => x)).Should().Be(d.ExpectedString("capabilities"));
            var saved = d.Expected.GetProperty("saved").GetBoolean();
            repo.Verify(r => r.SaveAsync(role, It.IsAny<long>(), UserId, It.IsAny<CancellationToken>()), saved ? Times.Once() : Times.Never());
            audit.Verify(a => a.LogAsync(AuditEvents.AdminRolePermissionsUpdated, UserId, null, It.IsAny<object?>(), It.IsAny<CancellationToken>()), saved ? Times.Once() : Times.Never());
        }
        else
        {
            await AssertErrorAsync(act, d);
            repo.Verify(r => r.SaveAsync(It.IsAny<UserRole>(), It.IsAny<long>(), It.IsAny<Guid?>(), It.IsAny<CancellationToken>()), Times.Never);
        }
    }
}
