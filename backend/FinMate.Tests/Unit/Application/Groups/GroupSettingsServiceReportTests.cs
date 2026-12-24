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

public class GroupSettingsServiceReportTests(ITestOutputHelper output)
{
    public static IEnumerable<object[]> Cases => UnitReportCaseData.Ids("Function330", typeof(GroupSettingsServiceReportTests).FullName!);

    private static int? OptInt(UnitReportCaseData d, string k)
        => d.Input.GetProperty(k) is { ValueKind: System.Text.Json.JsonValueKind.Number } v ? v.GetInt32() : null;

    [Theory, MemberData(nameof(Cases))]
    public async Task Update_ReportCase(string caseId)
    {
        var d = UnitReportCaseData.Load(caseId); d.Record(output);
        var c = new ReportServiceMocks();
        var group = new Group { Id = EntityId, ClosingDay = 5, RequireApprovalAboveCents = 1_000_000 };
        var setup = c.M<IGroupAccessService>().Setup(r => r.RequireOwnerAsync(EntityId, UserId, It.IsAny<CancellationToken>()));
        if (d.InputBool("isOwner")) setup.ReturnsAsync(new GroupAccess(group, new GroupMember { UserId = UserId, Role = GroupRole.Owner, AlertsEnabled = true }, GroupPermissions.All));
        else setup.ThrowsAsync(new ForbiddenException("no"));

        var approval = d.Input.GetProperty("requireApprovalAboveCents") is { ValueKind: System.Text.Json.JsonValueKind.Number } a ? a.GetInt64() : (long?)null;
        var time = d.InputString("weeklySummaryTime");
        var cmd = new UpdateGroupSettingsCommand(UserId, EntityId, OptInt(d, "closingDay"), Enum.Parse<DebtSettlementMethod>(d.InputString("debtMethod")),
            approval, d.InputBool("notifyOnNewTransaction"), d.InputBool("weeklySummary"), d.Input.GetProperty("weeklySummaryDay").GetInt32(), time == "null" ? null : time);
        var act = () => c.Create<GroupSettingsService>().UpdateAsync(cmd);
        if (d.ExpectedString("outcome") != "Success")
        {
            await AssertErrorAsync(act, d);
            c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
            return;
        }
        var dto = await act();
        (dto.ClosingDay?.ToString() ?? "null").Should().Be(d.ExpectedString("closingDay"));
        (dto.RequireApprovalAboveCents?.ToString() ?? "null").Should().Be(d.ExpectedString("requireApprovalAboveCents"));
        dto.WeeklySummaryTime.Should().Be(d.ExpectedString("weeklySummaryTime"));
        dto.AlertsEnabled.Should().BeTrue();
        c.M<IGroupRepository>().Verify(r => r.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
